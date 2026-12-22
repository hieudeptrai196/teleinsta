package main

import (
	"context"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"errors"
	"io"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"

	"maunium.net/go/mautrix"
	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/database"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/bridgev2/status"
	"maunium.net/go/mautrix/event"
	"maunium.net/go/mautrix/id"
	"maunium.net/go/mautrix/mediaproxy"
)

const (
	serverName  = "teleinsta.local"
	me          = id.UserID("@me:" + serverName)
	bot         = id.UserID("@bot:" + serverName)
	ghostPrefix = "@p_"
	mediaPrefix = "mxc://" + serverName + "/"
)

var errUnsupported = errors.New("not supported")

// host stands in for the chat server that the bridge library normally talks to.
// Everything the library "sends" to that server is stored locally and reported to the app.
type host struct {
	bridge   *bridgev2.Bridge
	store    *store
	out      *output
	mediaDir string

	connected func() // runs whenever the network is reached

	outgoing    sync.Map // event ID -> *outgoing
	background  sync.WaitGroup
	shown       sync.Map // chats whose newest messages the app has asked for
	downloads   chan struct{}
	downloading sync.Map
}

func newHost(s *store, out *output, mediaDir string) *host {
	return &host{store: s, out: out, mediaDir: mediaDir, downloads: make(chan struct{}, 3)}
}

var _ bridgev2.MatrixConnector = (*host)(nil)

func (h *host) Init(br *bridgev2.Bridge) { h.bridge = br }

func (h *host) Start(context.Context) error {
	// Pictures are fetched when a chat is opened, not all at once after signing in.
	if network, ok := h.bridge.Network.(bridgev2.DirectMediableNetwork); ok {
		network.SetUseDirectMedia()
	}
	return os.MkdirAll(h.mediaDir, 0o700)
}

func (h *host) PreStop() {}
func (h *host) Stop()    {}

func (h *host) GetCapabilities() *bridgev2.MatrixCapabilities {
	return &bridgev2.MatrixCapabilities{AutoJoinInvites: true, BatchSending: true, ArbitraryMemberChange: true}
}

func (h *host) ServerName() string { return serverName }

func (h *host) BotIntent() bridgev2.MatrixAPI { return &actor{h, bot} }

func (h *host) FormatGhostMXID(userID networkid.UserID) id.UserID {
	return id.UserID(ghostPrefix + hex.EncodeToString([]byte(userID)) + ":" + serverName)
}

func (h *host) ParseGhostMXID(userID id.UserID) (networkid.UserID, bool) {
	encoded, ok := strings.CutPrefix(string(userID), ghostPrefix)
	if !ok {
		return "", false
	}
	encoded, ok = strings.CutSuffix(encoded, ":"+serverName)
	if !ok {
		return "", false
	}
	decoded, err := hex.DecodeString(encoded)
	return networkid.UserID(decoded), err == nil
}

func (h *host) GhostIntent(userID networkid.UserID) bridgev2.MatrixAPI {
	return &actor{h, h.FormatGhostMXID(userID)}
}

func (h *host) NewUserIntent(_ context.Context, userID id.UserID, _ string) (bridgev2.MatrixAPI, string, error) {
	return &actor{h, userID}, "", nil
}

func (h *host) SendBridgeStatus(_ context.Context, state *status.BridgeState) error {
	h.out.event("state", stateDTO{
		Network: h.store.net.ID, State: string(state.StateEvent), Error: string(state.Error), Name: neutralName(state.RemoteName), History: historyOf(*state),
	})
	if state.StateEvent == status.StateConnected {
		h.connected()
	}
	return nil
}

func (h *host) GenerateContentURI(_ context.Context, mediaID networkid.MediaID) (id.ContentURIString, error) {
	return id.ContentURIString(mediaPrefix + base64.RawURLEncoding.EncodeToString(mediaID)), nil
}

func (h *host) ParseContentURI(_ context.Context, uri id.ContentURIString) (networkid.MediaID, error) {
	encoded, ok := strings.CutPrefix(string(uri), mediaPrefix)
	if !ok {
		return nil, errors.New("not a media address")
	}
	return base64.RawURLEncoding.DecodeString(encoded)
}

func (h *host) GetPowerLevels(context.Context, id.RoomID) (*event.PowerLevelsEventContent, error) {
	return &event.PowerLevelsEventContent{Users: map[id.UserID]int{bot: 9001}}, nil
}

func (h *host) GetMembers(ctx context.Context, roomID id.RoomID) (map[id.UserID]*event.MemberEventContent, error) {
	people, err := h.store.members(ctx, string(roomID))
	if err != nil {
		return nil, err
	}
	members := make(map[id.UserID]*event.MemberEventContent, len(people))
	for _, person := range people {
		members[id.UserID(person)] = &event.MemberEventContent{Membership: event.MembershipJoin}
	}
	return members, nil
}

func (h *host) GetMemberInfo(ctx context.Context, roomID id.RoomID, userID id.UserID) (*event.MemberEventContent, error) {
	members, err := h.GetMembers(ctx, roomID)
	if err != nil {
		return nil, err
	}
	return members[userID], nil
}

func hash(parts ...string) string {
	sum := sha256.New()
	for _, part := range parts {
		sum.Write([]byte(part))
		sum.Write([]byte{0})
	}
	return base64.RawURLEncoding.EncodeToString(sum.Sum(nil))
}

func (h *host) GenerateDeterministicRoomID(key networkid.PortalKey) id.RoomID {
	return id.RoomID("!" + hash(string(key.ID), string(key.Receiver)))
}

func (h *host) GenerateDeterministicEventID(roomID id.RoomID, _ networkid.PortalKey, messageID networkid.MessageID, partID networkid.PartID) id.EventID {
	return id.EventID("$" + hash(string(roomID), string(messageID), string(partID)))
}

func (h *host) GenerateReactionEventID(roomID id.RoomID, target *database.Message, sender networkid.UserID, emojiID networkid.EmojiID) id.EventID {
	return id.EventID("$" + hash(string(roomID), string(target.ID), string(target.PartID), string(sender), string(emojiID)))
}

// BatchSend stores history. The app hears about the chat once, not about every old message.
func (h *host) BatchSend(ctx context.Context, roomID id.RoomID, req *mautrix.ReqBeeperBatchSend, _ []*bridgev2.MatrixSendExtra) (*mautrix.RespBeeperBatchSend, error) {
	resp := &mautrix.RespBeeperBatchSend{}
	// Messages missed while offline belong at the end of a chat that may be open right now.
	stored, err := h.store.messages(ctx, string(roomID), "", 1)
	if err != nil {
		return nil, err
	}
	catchingUp := req.Forward && len(stored) > 0
	var changed []string
	var newest int64
	var newestOther *event.Event
	for _, evt := range req.Events {
		message, err := h.apply(ctx, evt.ID, roomID, evt.Sender, evt.Type, &evt.Content, evt.Timestamp)
		if err != nil {
			return nil, err
		}
		changed = append(changed, message)
		newest = max(newest, evt.Timestamp)
		if evt.Sender != me && message == string(evt.ID) && (newestOther == nil || evt.Timestamp >= newestOther.Timestamp) {
			newestOther = evt
		}
		resp.EventIDs = append(resp.EventIDs, evt.ID)
	}
	if req.MarkReadBy == me {
		if err := h.store.markRead(ctx, string(roomID), "", newest); err != nil {
			return nil, err
		}
	}
	if newestOther != nil {
		seen, err := h.store.markSeen(ctx, string(roomID), string(newestOther.ID))
		if err != nil {
			return nil, err
		}
		changed = append(changed, seen)
	}
	if _, shown := h.shown.Load(string(roomID)); catchingUp || shown {
		for _, message := range changed {
			h.messageChanged(ctx, message)
		}
	}
	h.chatChanged(ctx, roomID)
	return resp, nil
}

// apply stores one event and returns the ID of the message it changed.
func (h *host) apply(ctx context.Context, eventID id.EventID, roomID id.RoomID, sender id.UserID, kind event.Type, c *event.Content, ts int64) (string, error) {
	room := string(roomID)
	switch parsed := c.Parsed.(type) {
	case *event.ReactionEventContent:
		target := string(parsed.RelatesTo.EventID)
		return target, h.store.putReaction(ctx, string(eventID), room, target, string(sender), parsed.RelatesTo.Key)
	case *event.RedactionEventContent:
		message, removed, err := h.store.remove(ctx, string(parsed.Redacts))
		if removed && err == nil {
			h.out.event("removed", removedDTO{Network: h.store.net.ID, Chat: room, Message: message})
			return "", nil
		}
		return message, err
	case *event.MessageEventContent:
		if parsed.RelatesTo != nil && parsed.RelatesTo.Type == event.RelReplace {
			edited := parsed.NewContent
			if edited == nil {
				edited = parsed
			}
			target := string(parsed.RelatesTo.EventID)
			return target, h.store.editMessage(ctx, target, convert(edited, c.Raw))
		}
		return string(eventID), h.store.putMessage(ctx, string(eventID), room, string(sender), ts, convert(parsed, c.Raw))
	default:
		if kind == event.EventMessage || kind == event.EventSticker {
			return string(eventID), h.store.putMessage(ctx, string(eventID), room, string(sender), ts, content{Text: unsupported})
		}
		// Polls and other special events are not shown yet.
		return "", nil
	}
}

func (h *host) chatChanged(ctx context.Context, roomID id.RoomID) {
	chats, err := h.store.chats(ctx, string(roomID), time.Now().UnixMilli())
	if err == nil && len(chats) == 1 {
		h.presentChat(&chats[0])
		h.out.event("chat", chats[0])
	}
}

func (h *host) chatChangedID(ctx context.Context, chat string) { h.chatChanged(ctx, id.RoomID(chat)) }

func (h *host) messageChanged(ctx context.Context, messageID string) {
	if messageID == "" {
		return
	}
	if m, err := h.store.message(ctx, messageID); err == nil && m != nil {
		h.present(ctx, m)
		h.out.event("message", m)
	}
}

// myself returns the person the library knows the user as, or nothing without an account.
func (h *host) myself(ctx context.Context) string {
	user, err := h.bridge.GetUserByMXID(ctx, me)
	if err != nil {
		return ""
	}
	for _, login := range user.GetUserLogins() {
		return string(h.FormatGhostMXID(networkid.UserID(login.ID)))
	}
	return ""
}

func (h *host) myPicture(ctx context.Context) string {
	return h.picture(h.store.avatarOf(ctx, h.myself(ctx)), h.myPictureChanged)
}

func (h *host) myPictureChanged(ctx context.Context) {
	path := h.myPicture(ctx)
	if path == "" && h.store.avatarOf(ctx, h.myself(ctx)) != "" {
		return // Reported once it is downloaded.
	}
	h.out.event("me", meDTO{Network: h.store.net.ID, Avatar: path})
}

func (h *host) mediaPath(uri string) string {
	return filepath.Join(h.mediaDir, hash(uri))
}

// present fills in the local paths of pictures and starts downloading the missing ones.
func (h *host) present(ctx context.Context, m *messageDTO) {
	m.SenderAvatar = h.picture(h.store.avatarOf(ctx, m.senderID), nil)
	m.Mentions = h.store.mentions(ctx, m.Chat, m.Text)
	for i := range m.Attachments {
		a := &m.Attachments[i]
		if a.Kind != "image" || a.URI == "" {
			continue
		}
		a.Path = h.picture(a.URI, func(ctx context.Context) { h.messageChanged(ctx, m.ID) })
	}
}

func (h *host) presentChat(c *chatDTO) {
	c.Avatar = h.picture(c.avatarURI, func(ctx context.Context) { h.chatChangedID(ctx, c.ID) })
}

// picture returns the local path, or an empty one while it is being downloaded. ready runs once it is there;
// without it nothing is downloaded.
func (h *host) picture(uri string, ready func(context.Context)) string {
	if uri == "" {
		return ""
	}
	path := h.mediaPath(uri)
	if _, err := os.Stat(path); err == nil {
		return path
	}
	if ready != nil {
		if _, busy := h.downloading.LoadOrStore(uri, true); !busy {
			h.background.Go(func() { h.download(uri, ready) })
		}
	}
	return ""
}

func (h *host) download(uri string, ready func(context.Context)) {
	h.downloads <- struct{}{}
	defer func() { <-h.downloads }()
	ctx, cancel := context.WithTimeout(h.bridge.BackgroundCtx, 2*time.Minute)
	defer cancel()
	err := h.fetch(ctx, uri)
	if err != nil {
		// Do not ask for the same picture again until the app restarts.
		return
	}
	h.downloading.Delete(uri)
	ready(ctx)
}

func (h *host) fetch(ctx context.Context, uri string) error {
	network, ok := h.bridge.Network.(bridgev2.DirectMediableNetwork)
	if !ok {
		return errors.New("this network has no separate downloads")
	}
	mediaID, err := h.ParseContentURI(ctx, id.ContentURIString(uri))
	if err != nil {
		return err
	}
	resp, err := network.Download(ctx, mediaID, nil)
	if err != nil {
		return err
	}
	return h.saveMedia(uri, func(file *os.File) error {
		switch r := resp.(type) {
		case *mediaproxy.GetMediaResponseURL:
			return errors.New("unexpected media address")
		case mediaproxy.GetMediaResponseWriter:
			_, err := r.WriteTo(file)
			return err
		case *mediaproxy.GetMediaResponseFile:
			_, err := r.Callback(file)
			return err
		default:
			return errors.New("unexpected media response")
		}
	})
}

// saveMedia only makes the file visible under its final name once it is complete.
func (h *host) saveMedia(uri string, write func(*os.File) error) error {
	// Signing out deletes the folder.
	if err := os.MkdirAll(h.mediaDir, 0o700); err != nil {
		return err
	}
	file, err := os.CreateTemp(h.mediaDir, "part-*")
	if err != nil {
		return err
	}
	defer os.Remove(file.Name())
	err = write(file)
	if closeErr := file.Close(); err == nil {
		err = closeErr
	}
	if err != nil {
		return err
	}
	return os.Rename(file.Name(), h.mediaPath(uri))
}

// actor is a person, the user or the library itself doing something in a chat.
type actor struct {
	host *host
	id   id.UserID
}

var _ bridgev2.MatrixAPI = (*actor)(nil)

func (a *actor) GetMXID() id.UserID   { return a.id }
func (a *actor) IsDoublePuppet() bool { return a.id == me }

func (a *actor) SendMessage(ctx context.Context, roomID id.RoomID, kind event.Type, c *event.Content, extra *bridgev2.MatrixSendExtra) (*mautrix.RespSendEvent, error) {
	eventID := id.EventID("$" + hash(string(roomID), string(a.id), time.Now().String()))
	ts := time.Now().UnixMilli()
	if extra != nil {
		if !extra.Timestamp.IsZero() {
			ts = extra.Timestamp.UnixMilli()
		}
		// A message that arrives twice must keep the same ID.
		if m := extra.MessageMeta; m != nil && m.ID != "" && kind != event.EventRedaction && !isEdit(c) {
			eventID = a.host.GenerateDeterministicEventID(roomID, m.Room, m.ID, m.PartID)
		}
	}
	if a.id == me && kind == event.EventMessage && !isEdit(c) {
		// Answering from another device means everything before it was read. This comes first, because
		// the chat can be reported from elsewhere as soon as the message is stored.
		if err := a.host.store.markRead(ctx, string(roomID), "", ts); err != nil {
			return nil, err
		}
	}
	changed, err := a.host.apply(ctx, eventID, roomID, a.id, kind, c, ts)
	if err != nil {
		return nil, err
	}
	a.host.messageChanged(ctx, changed)
	if a.id != me && a.id != bot && changed == string(eventID) {
		// Whoever writes has read what came before.
		seen, err := a.host.store.markSeen(ctx, string(roomID), string(eventID))
		if err != nil {
			return nil, err
		}
		a.host.messageChanged(ctx, seen)
	}
	a.host.chatChanged(ctx, roomID)
	return &mautrix.RespSendEvent{EventID: eventID}, nil
}

func isEdit(c *event.Content) bool {
	m, ok := c.Parsed.(*event.MessageEventContent)
	return ok && m.RelatesTo != nil && m.RelatesTo.Type == event.RelReplace
}

func (a *actor) SendState(ctx context.Context, roomID id.RoomID, _ event.Type, stateKey string, c *event.Content, _ time.Time) (*mautrix.RespSendEvent, error) {
	var err error
	switch parsed := c.Parsed.(type) {
	case *event.RoomNameEventContent:
		err = a.host.store.exec(ctx, `UPDATE tl_chat SET name=?1 WHERE id=?2`, neutralName(parsed.Name), string(roomID))
	case *event.RoomAvatarEventContent:
		err = a.host.store.exec(ctx, `UPDATE tl_chat SET avatar=?1 WHERE id=?2`, string(parsed.URL), string(roomID))
	case *event.MemberEventContent:
		err = a.host.store.setMember(ctx, string(roomID), stateKey, parsed.Membership == event.MembershipJoin || parsed.Membership == event.MembershipInvite)
	default:
		return &mautrix.RespSendEvent{EventID: "$state"}, nil
	}
	if err != nil {
		return nil, err
	}
	a.host.chatChanged(ctx, roomID)
	return &mautrix.RespSendEvent{EventID: "$state"}, nil
}

func (a *actor) MarkRead(ctx context.Context, roomID id.RoomID, eventID id.EventID, ts time.Time) error {
	if a.id == bot {
		return nil
	}
	if a.id != me {
		seen, err := a.host.store.markSeen(ctx, string(roomID), string(eventID))
		if err != nil || seen == "" {
			return err
		}
		a.host.messageChanged(ctx, seen)
		a.host.chatChanged(ctx, roomID)
		return nil
	}
	if err := a.host.store.markRead(ctx, string(roomID), string(eventID), ts.UnixMilli()); err != nil {
		return err
	}
	a.host.chatChanged(ctx, roomID)
	return nil
}

func (a *actor) MarkUnread(context.Context, id.RoomID, bool) error { return nil }

func (a *actor) MarkTyping(context.Context, id.RoomID, bridgev2.TypingType, time.Duration) error {
	return nil
}

// DownloadMedia gives the library a file the user is sending.
func (a *actor) DownloadMedia(_ context.Context, uri id.ContentURIString, _ *event.EncryptedFileInfo) ([]byte, error) {
	return os.ReadFile(a.host.mediaPath(string(uri)))
}

func (a *actor) DownloadMediaToFile(context.Context, id.ContentURIString, *event.EncryptedFileInfo, bool, func(*os.File) error) error {
	return errUnsupported
}

func (a *actor) UploadMedia(_ context.Context, _ id.RoomID, data []byte, _, _ string) (id.ContentURIString, *event.EncryptedFileInfo, error) {
	uri := mediaPrefix + hash(string(data))
	return id.ContentURIString(uri), nil, a.host.saveMedia(uri, func(file *os.File) error {
		_, err := file.Write(data)
		return err
	})
}

func (a *actor) UploadMediaStream(_ context.Context, _ id.RoomID, _ int64, _ bool, cb bridgev2.FileStreamCallback) (id.ContentURIString, *event.EncryptedFileInfo, error) {
	uri := mediaPrefix + hash(time.Now().String(), string(a.id))
	return id.ContentURIString(uri), nil, a.host.saveMedia(uri, func(file *os.File) error {
		result, err := cb(file)
		if err != nil || result.ReplacementFile == "" {
			return err
		}
		defer os.Remove(result.ReplacementFile)
		replacement, err := os.Open(result.ReplacementFile)
		if err != nil {
			return err
		}
		defer replacement.Close()
		if _, err = file.Seek(0, io.SeekStart); err == nil {
			if err = file.Truncate(0); err == nil {
				_, err = io.Copy(file, replacement)
			}
		}
		return err
	})
}

func (a *actor) SetDisplayName(ctx context.Context, name string) error {
	return a.host.store.exec(ctx, `INSERT INTO tl_person (id, name) VALUES (?1, ?2) ON CONFLICT (id) DO UPDATE SET name=excluded.name`,
		string(a.id), neutralName(name))
}

func (a *actor) SetAvatarURL(ctx context.Context, uri id.ContentURIString) error {
	if err := a.host.store.exec(ctx, `INSERT INTO tl_person (id, name, avatar) VALUES (?1, '', ?2) ON CONFLICT (id) DO UPDATE SET avatar=excluded.avatar`,
		string(a.id), string(uri)); err != nil {
		return err
	}
	if string(a.id) == a.host.myself(ctx) {
		a.host.myPictureChanged(ctx)
	}
	chats, err := a.host.store.directChatsWith(ctx, string(a.id))
	for _, chat := range chats {
		a.host.chatChangedID(ctx, chat)
	}
	return err
}

func (a *actor) SetExtraProfileMeta(context.Context, any) error { return nil }
func (a *actor) SetProfile(context.Context, any) error          { return nil }

func (a *actor) CreateRoom(ctx context.Context, req *mautrix.ReqCreateRoom) (id.RoomID, error) {
	roomID := req.BeeperLocalRoomID
	if roomID == "" {
		return "", errUnsupported
	}
	isSpace := req.CreationContent["type"] == event.RoomTypeSpace
	if err := a.host.store.putChat(ctx, string(roomID), !req.IsDirect, isSpace); err != nil {
		return "", err
	}
	for _, person := range req.BeeperInitialMembers {
		if err := a.host.store.setMember(ctx, string(roomID), string(person), true); err != nil {
			return "", err
		}
	}
	for _, state := range req.InitialState {
		if name, ok := state.Content.Parsed.(*event.RoomNameEventContent); ok {
			if err := a.host.store.exec(ctx, `UPDATE tl_chat SET name=?1 WHERE id=?2`, neutralName(name.Name), string(roomID)); err != nil {
				return "", err
			}
		}
		if avatar, ok := state.Content.Parsed.(*event.RoomAvatarEventContent); ok {
			if err := a.host.store.exec(ctx, `UPDATE tl_chat SET avatar=?1 WHERE id=?2`, string(avatar.URL), string(roomID)); err != nil {
				return "", err
			}
		}
	}
	return roomID, nil
}

func (a *actor) DeleteRoom(ctx context.Context, roomID id.RoomID, _ bool) error {
	if err := a.host.store.deleteChat(ctx, string(roomID)); err != nil {
		return err
	}
	a.host.out.event("removed", removedDTO{Network: a.host.store.net.ID, Chat: string(roomID)})
	return nil
}

func (a *actor) EnsureJoined(ctx context.Context, roomID id.RoomID, _ ...bridgev2.EnsureJoinedParams) error {
	if a.id == bot {
		return nil
	}
	return a.host.store.setMember(ctx, string(roomID), string(a.id), true)
}

func (a *actor) EnsureInvited(ctx context.Context, roomID id.RoomID, userID id.UserID) error {
	return a.host.store.setMember(ctx, string(roomID), string(userID), true)
}

func (a *actor) TagRoom(ctx context.Context, roomID id.RoomID, tag event.RoomTag, isTagged bool) error {
	pinned := isTagged && tag == event.RoomTagFavourite
	if err := a.host.store.exec(ctx, `UPDATE tl_chat SET pinned=?1 WHERE id=?2`, pinned, string(roomID)); err != nil {
		return err
	}
	a.host.chatChanged(ctx, roomID)
	return nil
}

func (a *actor) MuteRoom(ctx context.Context, roomID id.RoomID, until time.Time) error {
	if err := a.host.store.exec(ctx, `UPDATE tl_chat SET muted_until=?1 WHERE id=?2`, until.UnixMilli(), string(roomID)); err != nil {
		return err
	}
	a.host.chatChanged(ctx, roomID)
	return nil
}

func (a *actor) GetEvent(context.Context, id.RoomID, id.EventID) (*event.Event, error) {
	return nil, errUnsupported
}
