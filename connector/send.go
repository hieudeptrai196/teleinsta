package main

import (
	"context"
	"errors"
	"image"
	_ "image/gif"
	_ "image/jpeg"
	_ "image/png"
	"io"
	"mime"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"

	"go.mau.fi/util/random"
	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/database"
	"maunium.net/go/mautrix/bridgev2/status"
	"maunium.net/go/mautrix/event"
	"maunium.net/go/mautrix/id"
)

// rejected means that the other side certainly did not get it. Every other error leaves that open,
// and the app must then not suggest that sending again is safe.
type rejected string

func (r rejected) Error() string { return "rejected:" + string(r) }

const maxUpload = 100 << 20

type outcome struct {
	event id.EventID
	err   error
}

// outgoing is something on its way. It is stored locally only once the network accepted it.
type outgoing struct {
	evt  *event.Event
	done chan outcome
}

// portalForSending also makes sure nothing waits in a queue: a message that leaves minutes later is a surprise.
func (s *service) portalForSending(ctx context.Context, chat string) (*bridgev2.Portal, error) {
	portal, err := s.bridge.GetPortalByMXID(ctx, id.RoomID(chat))
	if err != nil || portal == nil {
		return nil, rejected("unknown_chat")
	}
	logins, err := s.bridge.GetUserLoginsInPortal(ctx, portal.PortalKey)
	if err != nil || len(logins) == 0 || !logins[0].Client.IsLoggedIn() {
		return nil, rejected("signed_out")
	}
	switch logins[0].BridgeState.GetPrevUnsent().StateEvent {
	case status.StateConnected, status.StateBackfilling:
		return portal, nil
	default:
		return nil, rejected("offline")
	}
}

func (s *service) send(ctx context.Context, chat, text, replyTo, path string) (*messageDTO, error) {
	text = strings.TrimSpace(text)
	if text == "" && path == "" {
		return nil, rejected("empty")
	}
	portal, err := s.portalForSending(ctx, chat)
	if err != nil {
		return nil, err
	}
	content := &event.MessageEventContent{MsgType: event.MsgText, Body: text}
	if path != "" {
		if content, err = s.host.prepareFile(path); err != nil {
			return nil, err
		}
	}
	if replyTo != "" {
		content.RelatesTo = &event.RelatesTo{InReplyTo: &event.InReplyTo{EventID: id.EventID(replyTo)}}
	}
	messageID, err := s.dispatch(ctx, portal, event.EventMessage, content)
	if err != nil {
		return nil, err
	}
	message, err := s.store.message(ctx, string(messageID))
	if err != nil {
		return nil, err
	} else if message == nil {
		return nil, errors.New("sent but not stored")
	}
	s.host.present(ctx, message)
	return message, nil
}

// react sets my reaction, or removes it if emoji is empty.
func (s *service) react(ctx context.Context, chat, message, emoji string) error {
	if known, err := s.store.hasMessage(ctx, chat, message); err != nil {
		return err
	} else if !known {
		return rejected("unknown_message")
	}
	portal, err := s.portalForSending(ctx, chat)
	if err != nil {
		return err
	}
	if emoji != "" {
		_, err = s.dispatch(ctx, portal, event.EventReaction, &event.ReactionEventContent{
			RelatesTo: event.RelatesTo{Type: event.RelAnnotation, EventID: id.EventID(message), Key: emoji},
		})
	} else {
		mine, findErr := s.store.myReaction(ctx, message)
		if findErr != nil || mine == "" {
			return findErr
		}
		_, err = s.dispatch(ctx, portal, event.EventRedaction, &event.RedactionEventContent{Redacts: id.EventID(mine)})
	}
	if err == nil {
		s.host.messageChanged(ctx, message)
	}
	return err
}

// dispatch hands one thing to the network exactly once and waits for the result.
func (s *service) dispatch(ctx context.Context, portal *bridgev2.Portal, kind event.Type, parsed any) (id.EventID, error) {
	txn := random.String(24)
	if network, ok := s.bridge.Network.(bridgev2.TransactionIDGeneratingNetwork); ok {
		txn = string(network.GenerateTransactionID(me, portal.MXID, kind))
	}
	evt := &event.Event{
		ID: id.EventID(database.NetworkTxnMXIDPrefix + txn), RoomID: portal.MXID, Sender: me, Type: kind,
		Timestamp: time.Now().UnixMilli(), Content: event.Content{Parsed: parsed},
	}
	item := &outgoing{evt: evt, done: make(chan outcome, 1)}
	s.host.outgoing.Store(evt.ID, item)
	result := s.bridge.QueueMatrixEvent(s.bridge.BackgroundCtx, evt)
	if !result.Queued && !result.Success {
		if _, waiting := s.host.outgoing.LoadAndDelete(evt.ID); waiting {
			return "", rejected("refused")
		}
	}
	select {
	case o := <-item.done:
		return o.event, o.err
	case <-ctx.Done():
		// The entry stays: if the network accepts it later, it is still stored and shown.
		return "", errors.New("no answer")
	}
}

// SendMessageStatus is how the library reports what became of something the user sent.
func (h *host) SendMessageStatus(ctx context.Context, ms *bridgev2.MessageStatus, info *bridgev2.MessageStatusEventInfo) {
	if ms.Status == event.MessageStatusPending {
		return
	}
	value, ok := h.outgoing.LoadAndDelete(info.SourceEventID)
	if !ok {
		return
	}
	item := value.(*outgoing)
	if ms.Status != event.MessageStatusSuccess {
		item.done <- outcome{err: sendError(ms)}
		return
	}
	eventID := info.SourceEventID
	if info.NewEventID != "" {
		eventID = info.NewEventID
	}
	changed, err := h.apply(ctx, eventID, item.evt.RoomID, me, item.evt.Type, &item.evt.Content, item.evt.Timestamp)
	if err == nil && item.evt.Type == event.EventMessage {
		err = h.store.markRead(ctx, string(item.evt.RoomID), "", item.evt.Timestamp)
	}
	item.done <- outcome{event: id.EventID(changed), err: err}
	h.messageChanged(ctx, changed)
	h.chatChanged(ctx, item.evt.RoomID)
}

func sendError(ms *bridgev2.MessageStatus) error {
	if !ms.IsCertain {
		return errors.New("not confirmed")
	}
	for _, known := range []struct {
		err    error
		reason rejected
	}{
		{bridgev2.ErrNotLoggedIn, "signed_out"},
		{bridgev2.ErrMediaTooLarge, "too_large"},
		{bridgev2.ErrUnsupportedMediaType, "unsupported"},
		{bridgev2.ErrUnsupportedMessageType, "unsupported"},
		{bridgev2.ErrMediaConvertFailed, "unsupported"},
		{bridgev2.ErrMediaReuploadFailed, "upload_failed"},
	} {
		var plain bridgev2.MessageStatus
		if errors.Is(ms.InternalError, known.err) || errors.As(known.err, &plain) && errors.Is(ms.InternalError, plain.InternalError) {
			return known.reason
		}
	}
	return rejected("refused")
}

// prepareFile copies the chosen file next to the received ones, so it can be uploaded and shown afterwards.
func (h *host) prepareFile(path string) (*event.MessageEventContent, error) {
	source, err := os.Open(path)
	if err != nil {
		return nil, rejected("unreadable")
	}
	defer source.Close()
	info, err := source.Stat()
	if err != nil || !info.Mode().IsRegular() || info.Size() == 0 {
		return nil, rejected("unreadable")
	} else if info.Size() > maxUpload {
		return nil, rejected("too_large")
	}
	uri := mediaPrefix + hash("outgoing", random.String(24))
	if err = h.saveMedia(uri, func(file *os.File) error {
		_, err := io.Copy(file, source)
		return err
	}); err != nil {
		return nil, rejected("unreadable")
	}

	name := filepath.Base(path)
	details := &event.FileInfo{Size: int(info.Size()), MimeType: fileType(h.mediaPath(uri), name)}
	content := &event.MessageEventContent{MsgType: event.MsgFile, Body: name, FileName: name, URL: id.ContentURIString(uri), Info: details}
	switch kind, _, _ := strings.Cut(details.MimeType, "/"); kind {
	case "image":
		content.MsgType = event.MsgImage
		if file, err := os.Open(h.mediaPath(uri)); err == nil {
			if size, _, err := image.DecodeConfig(file); err == nil {
				details.Width, details.Height = size.Width, size.Height
			}
			_ = file.Close()
		}
	case "video":
		content.MsgType = event.MsgVideo
	case "audio":
		content.MsgType = event.MsgAudio
	}
	return content, nil
}

// fileType trusts the content first, because names lie, and the name for what the content does not tell.
func fileType(path, name string) string {
	kind := "application/octet-stream"
	if file, err := os.Open(path); err == nil {
		head := make([]byte, 512)
		n, _ := io.ReadFull(file, head)
		_ = file.Close()
		head = head[:n]
		kind = http.DetectContentType(head)
		if n >= 12 && string(head[4:8]) == "ftyp" {
			switch brand := string(head[8:12]); {
			case strings.HasPrefix(brand, "M4A"), strings.HasPrefix(brand, "M4B"):
				kind = "audio/mp4"
			case strings.HasPrefix(brand, "qt"):
				kind = "video/quicktime"
			}
		}
	}
	if kind == "application/octet-stream" || kind == "application/zip" || strings.HasPrefix(kind, "text/") {
		if byName := knownTypes[strings.ToLower(filepath.Ext(name))]; byName != "" {
			kind = byName
		} else if byName, _, _ := mime.ParseMediaType(mime.TypeByExtension(filepath.Ext(name))); byName != "" {
			kind = byName
		}
	}
	kind, _, _ = strings.Cut(kind, ";")
	switch kind {
	case "audio/wave":
		return "audio/wav"
	case "application/ogg":
		return "audio/ogg"
	}
	return kind
}

// Windows' own list depends on what is installed.
var knownTypes = map[string]string{
	".mp3": "audio/mpeg", ".m4a": "audio/mp4", ".aac": "audio/aac", ".mp4": "video/mp4", ".mov": "video/quicktime", ".pdf": "application/pdf", ".zip": "application/zip",
	".docx": "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
	".xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
	".pptx": "application/vnd.openxmlformats-officedocument.presentationml.presentation",
}

var extensions = map[string]string{
	"image/jpeg": ".jpg", "image/png": ".png", "image/gif": ".gif", "image/webp": ".webp", "audio/mpeg": ".mp3", "audio/mp4": ".m4a",
	"audio/ogg": ".ogg", "audio/wav": ".wav", "video/mp4": ".mp4", "video/webm": ".webm", "video/quicktime": ".mov", "application/pdf": ".pdf",
}

// media downloads something the user wants to open and returns a path with a proper extension, which players need.
func (s *service) media(ctx context.Context, uri string) (string, error) {
	path := s.host.mediaPath(uri)
	if _, err := os.Stat(path); err != nil {
		if err = s.host.fetch(ctx, uri); err != nil {
			return "", errors.New("download failed")
		}
	}
	named := path + extensions[fileType(path, "")]
	if named == path {
		return path, nil
	}
	if _, err := os.Stat(named); err != nil {
		if err = os.Link(path, named); err != nil {
			return path, nil
		}
	}
	return named, nil
}
