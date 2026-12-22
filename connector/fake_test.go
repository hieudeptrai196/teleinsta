package main

import (
	"context"
	"errors"
	"fmt"
	"io"
	"strings"
	"sync/atomic"
	"time"

	"go.mau.fi/util/configupgrade"
	"go.mau.fi/util/ptr"
	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/database"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/bridgev2/simplevent"
	"maunium.net/go/mautrix/bridgev2/status"
	"maunium.net/go/mautrix/event"
	"maunium.net/go/mautrix/mediaproxy"
)

// fakeNetwork is an invented messaging service with one direct chat (with "an") and one group.
type fakeNetwork struct {
	asked   atomic.Int32
	faces   map[networkid.UserID][]byte
	bridge  *bridgev2.Bridge
	client  *fakeClient
	history int
	quiet   bool          // people are only described along with a chat
	slow    time.Duration // how long older messages take
	skipped atomic.Bool   // encrypted history was not restored
	missed  int           // messages that arrived while offline
	sent    int           // anything that would have reached the other side
	reads   int
	last    *bridgev2.MatrixMessage
	data    []byte // content of the last file sent
	answer  func() error
}

func (n *fakeNetwork) describe() network {
	return network{ID: "fake", Name: "Fake", Flow: "cookies", Settings: "{}", Restore: "restore", New: func() bridgev2.NetworkConnector { return n }}
}

func (n *fakeNetwork) Init(br *bridgev2.Bridge)    { n.bridge = br }
func (n *fakeNetwork) Start(context.Context) error { return nil }
func (n *fakeNetwork) GetName() bridgev2.BridgeName {
	return bridgev2.BridgeName{DisplayName: "Fake", NetworkID: "fake", BeeperBridgeType: "fake", DefaultPort: 1}
}
func (n *fakeNetwork) GetDBMetaTypes() database.MetaTypes { return database.MetaTypes{} }
func (n *fakeNetwork) GetCapabilities() *bridgev2.NetworkGeneralCapabilities {
	return &bridgev2.NetworkGeneralCapabilities{}
}
func (n *fakeNetwork) GetConfig() (string, any, configupgrade.Upgrader) {
	return "", &struct{}{}, configupgrade.NoopUpgrader
}
func (n *fakeNetwork) GetBridgeInfoVersion() (int, int) { return 1, 1 }
func (n *fakeNetwork) GetLoginFlows() []bridgev2.LoginFlow {
	return []bridgev2.LoginFlow{{ID: "cookies"}}
}
func (n *fakeNetwork) LoadUserLogin(_ context.Context, login *bridgev2.UserLogin) error {
	n.client = &fakeClient{net: n, login: login}
	login.Client = n.client
	return nil
}
func (n *fakeNetwork) CreateLogin(_ context.Context, user *bridgev2.User, flow string) (bridgev2.LoginProcess, error) {
	if flow == "restore" {
		return &fakeRestore{net: n}, nil
	}
	return &fakeLogin{user: user}, nil
}
func (n *fakeNetwork) SetUseDirectMedia() {}
func (n *fakeNetwork) Download(_ context.Context, id networkid.MediaID, _ map[string]string) (mediaproxy.GetMediaResponse, error) {
	return &mediaproxy.GetMediaResponseData{Reader: io.NopCloser(strings.NewReader("picture " + string(id)))}, nil
}

type fakeLogin struct{ user *bridgev2.User }

func (l *fakeLogin) Start(context.Context) (*bridgev2.LoginStep, error) {
	return &bridgev2.LoginStep{Type: bridgev2.LoginStepTypeCookies, StepID: "cookies", CookiesParams: &bridgev2.LoginCookiesParams{
		URL: "https://example.test/", WaitForURLPattern: "^https://example\\.test/home$",
		Fields: []bridgev2.LoginCookieField{{ID: "session", Required: true, Sources: []bridgev2.LoginCookieFieldSource{
			{Type: bridgev2.LoginCookieTypeCookie, Name: "session", CookieDomain: "example.test"},
		}}},
	}}, nil
}
func (l *fakeLogin) Cancel() {}
func (l *fakeLogin) SubmitCookies(ctx context.Context, cookies map[string]string) (*bridgev2.LoginStep, error) {
	if cookies["session"] == "" {
		return nil, errors.New("missing cookie")
	}
	login, err := l.user.NewLogin(ctx, &database.UserLogin{ID: "self", RemoteName: "Bình"}, nil)
	if err != nil {
		return nil, err
	}
	login.Client.Connect(ctx)
	return &bridgev2.LoginStep{Type: bridgev2.LoginStepTypeComplete, StepID: "done",
		CompleteParams: &bridgev2.LoginCompleteParams{UserLoginID: login.ID, UserLogin: login}}, nil
}

// fakeRestore asks for the PIN of an account that is already signed in.
type fakeRestore struct {
	net   *fakeNetwork
	login *bridgev2.UserLogin
}

func (r *fakeRestore) Start(context.Context) (*bridgev2.LoginStep, error) {
	return nil, errors.New("no account")
}
func (r *fakeRestore) StartWithOverride(_ context.Context, login *bridgev2.UserLogin) (*bridgev2.LoginStep, error) {
	r.login = login
	return &bridgev2.LoginStep{Type: bridgev2.LoginStepTypeUserInput, StepID: "pin",
		UserInputParams: &bridgev2.LoginUserInputParams{Fields: []bridgev2.LoginInputDataField{{ID: "pin"}}}}, nil
}
func (r *fakeRestore) Cancel() {}
func (r *fakeRestore) SubmitUserInput(_ context.Context, input map[string]string) (*bridgev2.LoginStep, error) {
	if input["pin"] != "123456" {
		return nil, errors.New("wrong")
	}
	r.net.skipped.Store(false)
	return &bridgev2.LoginStep{Type: bridgev2.LoginStepTypeComplete, StepID: "done",
		CompleteParams: &bridgev2.LoginCompleteParams{UserLoginID: r.login.ID, UserLogin: r.login}}, nil
}

func (c *fakeClient) FillBridgeState(state status.BridgeState) status.BridgeState {
	history := "restored"
	if c.net.skipped.Load() {
		history = "skipped"
	}
	state.Info = map[string]any{"encrypted_history": history}
	return state
}

type fakeClient struct {
	net   *fakeNetwork
	login *bridgev2.UserLogin
}

func init() { olderWait = 300 * time.Millisecond }
func init() { picturesAfter, pictureEvery = []time.Duration{0, 200 * time.Millisecond}, 0 }

func (n *fakeNetwork) face(person networkid.UserID) []byte {
	if data := n.faces[person]; data != nil {
		return data
	}
	return []byte("face of " + string(person))
}

func (c *fakeClient) Connect(context.Context) {
	c.login.BridgeState.Send(status.BridgeState{StateEvent: status.StateConnected})
}
func (c *fakeClient) Disconnect()                  {}
func (c *fakeClient) IsLoggedIn() bool             { return true }
func (c *fakeClient) LogoutRemote(context.Context) {}
func (c *fakeClient) IsThisUser(_ context.Context, id networkid.UserID) bool {
	return id == "self"
}
func (c *fakeClient) GetCapabilities(context.Context, *bridgev2.Portal) *event.RoomFeatures {
	return &event.RoomFeatures{Reply: event.CapLevelFullySupported, File: event.FileFeatureMap{
		event.MsgImage: {MimeTypes: map[string]event.CapabilitySupportLevel{"image/png": event.CapLevelFullySupported}, MaxSize: 1000},
	}}
}
func (c *fakeClient) HandleMatrixMessage(ctx context.Context, msg *bridgev2.MatrixMessage) (*bridgev2.MatrixMessageResponse, error) {
	c.net.sent++
	c.net.last = msg
	if msg.Content.URL != "" {
		c.net.data, _ = c.net.bridge.Bot.DownloadMedia(ctx, msg.Content.URL, nil)
	}
	if c.net.answer != nil {
		if err := c.net.answer(); err != nil {
			return nil, err
		}
	}
	return &bridgev2.MatrixMessageResponse{DB: &database.Message{
		ID: networkid.MessageID(fmt.Sprintf("sent%d", c.net.sent)), SenderID: "self", Timestamp: time.Now(),
	}}, nil
}
func (c *fakeClient) PreHandleMatrixReaction(_ context.Context, msg *bridgev2.MatrixReaction) (bridgev2.MatrixReactionPreResponse, error) {
	return bridgev2.MatrixReactionPreResponse{SenderID: "self", Emoji: msg.Content.RelatesTo.Key, MaxReactions: 1}, nil
}
func (c *fakeClient) HandleMatrixReaction(context.Context, *bridgev2.MatrixReaction) (*database.Reaction, error) {
	c.net.sent++
	return nil, nil
}
func (c *fakeClient) HandleMatrixReactionRemove(context.Context, *bridgev2.MatrixReactionRemove) error {
	c.net.sent++
	return nil
}
func (c *fakeClient) HandleMatrixReadReceipt(context.Context, *bridgev2.MatrixReadReceipt) error {
	c.net.reads++
	return nil
}
func (c *fakeClient) GetUserInfo(_ context.Context, ghost *bridgev2.Ghost) (*bridgev2.UserInfo, error) {
	if ghost.Name != "" || c.net.quiet {
		return nil, nil // Like the real one, which only answers for people it has no name for.
	}
	c.net.asked.Add(1)
	return c.describe(ghost.ID), nil
}
func (c *fakeClient) describe(person networkid.UserID) *bridgev2.UserInfo {
	names := map[networkid.UserID]string{"an": "An Nguyễn", "chi": "Chi Lê", "self": "Bình", "gone": "Instagram User"}
	face := func(context.Context) ([]byte, error) { return c.net.face(person), nil }
	return &bridgev2.UserInfo{Name: ptr.Ptr(names[person]), Avatar: &bridgev2.Avatar{ID: networkid.AvatarID(person), Get: face}}
}
func (c *fakeClient) GetChatInfo(_ context.Context, portal *bridgev2.Portal) (*bridgev2.ChatInfo, error) {
	member := func(id networkid.UserID) bridgev2.ChatMember {
		m := bridgev2.ChatMember{EventSender: c.sender(id), Membership: event.MembershipJoin}
		if c.net.quiet {
			m.UserInfo = c.describe(id)
		}
		return m
	}
	if portal.ID == "plain" {
		return &bridgev2.ChatInfo{Name: ptr.Ptr("Nhóm chưa có ảnh"), Type: ptr.Ptr(database.RoomTypeDefault), CanBackfill: true,
			Members: &bridgev2.ChatMemberList{IsFull: true, Members: []bridgev2.ChatMember{member("self"), member("an"), member("chi")}}}, nil
	}
	if portal.ID == "group" {
		return &bridgev2.ChatInfo{Name: ptr.Ptr("Nhóm du lịch"),
			Avatar: &bridgev2.Avatar{ID: "g", Get: func(context.Context) ([]byte, error) { return []byte("group picture"), nil }},
			Type:   ptr.Ptr(database.RoomTypeDefault), CanBackfill: true,
			Members: &bridgev2.ChatMemberList{IsFull: true, Members: []bridgev2.ChatMember{member("self"), member("an"), member("chi")}}}, nil
	}
	other := networkid.UserID(portal.ID)
	return &bridgev2.ChatInfo{Type: ptr.Ptr(database.RoomTypeDM), CanBackfill: true,
		Members: &bridgev2.ChatMemberList{IsFull: true, OtherUserID: other, Members: []bridgev2.ChatMember{member("self"), member(other)}}}, nil
}

// FetchMessages serves history messages h1 (oldest) to hN (newest), one minute apart.
func (c *fakeClient) FetchMessages(_ context.Context, p bridgev2.FetchMessagesParams) (*bridgev2.FetchMessagesResponse, error) {
	resp := &bridgev2.FetchMessagesResponse{Forward: p.Forward}
	newest := c.net.history
	if p.AnchorMessage != nil {
		if p.Forward {
			for i := range c.net.missed {
				resp.Messages = append(resp.Messages, &bridgev2.BackfillMessage{
					ConvertedMessage: text(fmt.Sprintf("bị lỡ %d", i+1)), Sender: c.sender("an"),
					ID: networkid.MessageID(fmt.Sprintf("missed%d", i)), Timestamp: time.Now().Add(time.Duration(i) * time.Second),
				})
			}
			return resp, nil
		}
		if _, err := fmt.Sscanf(string(p.AnchorMessage.ID), "h%d", &newest); err == nil {
			newest--
		}
	}
	if !p.Forward {
		time.Sleep(c.net.slow)
	}
	oldest := max(1, newest-p.Count+1)
	for i := oldest; i <= newest; i++ {
		resp.Messages = append(resp.Messages, &bridgev2.BackfillMessage{
			ConvertedMessage: text(fmt.Sprintf("tin %d", i)), Sender: c.sender("an"),
			ID: networkid.MessageID(fmt.Sprintf("h%d", i)), Timestamp: start.Add(time.Duration(i) * time.Minute),
		})
	}
	resp.HasMore = oldest > 1
	return resp, nil
}

var start = time.Now().Add(-48 * time.Hour).Truncate(time.Second)

func (c *fakeClient) sender(id networkid.UserID) bridgev2.EventSender {
	s := bridgev2.EventSender{Sender: id}
	if id == "self" {
		s.IsFromMe, s.SenderLogin = true, c.login.ID
	}
	return s
}

func text(body string) *bridgev2.ConvertedMessage {
	return &bridgev2.ConvertedMessage{Parts: []*bridgev2.ConvertedMessagePart{{
		Type: event.EventMessage, Content: &event.MessageEventContent{MsgType: event.MsgText, Body: body},
	}}}
}

func (c *fakeClient) meta(kind bridgev2.RemoteEventType, chat string, from networkid.UserID, at time.Time) simplevent.EventMeta {
	return simplevent.EventMeta{Type: kind, PortalKey: networkid.PortalKey{ID: networkid.PortalID(chat), Receiver: c.login.ID},
		Sender: c.sender(from), CreatePortal: true, Timestamp: at}
}

func (c *fakeClient) receive(chat, id string, from networkid.UserID, at time.Time, message *bridgev2.ConvertedMessage) {
	c.login.QueueRemoteEvent(&simplevent.PreConvertedMessage{
		EventMeta: c.meta(bridgev2.RemoteEventMessage, chat, from, at), ID: networkid.MessageID(id), Data: message,
	})
}
