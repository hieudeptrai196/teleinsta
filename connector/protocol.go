package main

import (
	"encoding/json"
	"io"
	"sync"
)

// The app and this program exchange one JSON object per line over stdin and stdout.
// "send" and "react" act on the network once and never retry. "read" is local: the other side is not told.
// "seen" on a message goes the other way: someone else has read my message.

type request struct {
	ID      int64             `json:"id"`
	Op      string            `json:"op"`
	Network string            `json:"network"`
	Chat    string            `json:"chat"`
	Before  string            `json:"before"`
	Limit   int               `json:"limit"`
	Values  map[string]string `json:"values"`
	// Text, ReplyTo and Path belong to "send", Message and Emoji to "react", URI to "media".
	Text    string `json:"text"`
	ReplyTo string `json:"replyTo"`
	Path    string `json:"path"`
	Message string `json:"message"`
	Emoji   string `json:"emoji"`
	URI     string `json:"uri"`
	// Dir and Key are only used by "init".
	Dir string `json:"dir"`
	Key string `json:"key"`
}

type response struct {
	ID     int64  `json:"id,omitempty"`
	Result any    `json:"result,omitempty"`
	Error  string `json:"error,omitempty"`
	// Event is set instead of ID for things that happen on their own: "chat", "message", "removed", "state", "me".
	Event string `json:"event,omitempty"`
	Data  any    `json:"data,omitempty"`
}

type chatDTO struct {
	ID            string `json:"id"`
	Title         string `json:"title"`
	Network       string `json:"network"`
	NetworkName   string `json:"networkName"`
	IsGroup       bool   `json:"isGroup"`
	LastActivity  int64  `json:"lastActivity"`
	Preview       string `json:"preview"`
	PreviewIsMine bool   `json:"previewIsMine"`
	PreviewSeen   bool   `json:"previewSeen,omitempty"`
	PreviewSender string `json:"previewSender,omitempty"` // only in groups, for messages of others
	Unread        int    `json:"unread"`
	IsPinned      bool   `json:"isPinned"`
	IsMuted       bool   `json:"isMuted"`
	Members       int    `json:"members"`
	Avatar        string `json:"avatar,omitempty"` // local path
	avatarURI     string
	previewFrom   string
}

type attachmentDTO struct {
	Kind     string `json:"kind"` // image, file, voice, video, shared
	Name     string `json:"name"`
	Path     string `json:"path,omitempty"`
	Size     int64  `json:"size,omitempty"`
	Duration int    `json:"duration,omitempty"` // milliseconds
	URI      string `json:"uri,omitempty"`
}

type reactionDTO struct {
	Emoji  string `json:"emoji"`
	Count  int    `json:"count"`
	IsMine bool   `json:"isMine"`
}

type messageDTO struct {
	ID          string          `json:"id"`
	Chat        string          `json:"chat"`
	Network     string          `json:"network"`
	Sender      string          `json:"sender"`
	IsMine      bool            `json:"isMine"`
	SentAt      int64           `json:"sentAt"`
	Text        string          `json:"text"`
	Attachments []attachmentDTO `json:"attachments,omitempty"`
	Reactions   []reactionDTO   `json:"reactions,omitempty"`
	// Mentions are the parts of the text that name a member of the group, such as "@An Bình".
	Mentions []string `json:"mentions,omitempty"`
	ReplyTo  string   `json:"replyTo,omitempty"`
	// Seen is only set for my messages: someone else in the chat has read this far.
	Seen bool `json:"seen,omitempty"`
	// SenderAvatar is a local path.
	SenderAvatar string `json:"senderAvatar,omitempty"`
	senderID     string
}

type removedDTO struct {
	Network string `json:"network"`
	Chat    string `json:"chat"`
	Message string `json:"message,omitempty"` // empty: the whole chat
}

type stateDTO struct {
	Network string `json:"network"`
	State   string `json:"state"`
	Error   string `json:"error,omitempty"`
	Name    string `json:"name,omitempty"`
	History string `json:"history,omitempty"` // available, skipped or restored
}

// meDTO is about the user's own account.
type meDTO struct {
	Network string `json:"network"`
	Avatar  string `json:"avatar,omitempty"` // local path
}

type stepDTO struct {
	Type string `json:"type"` // browser, input, done
	Step string `json:"step"`
	// browser
	URL     string           `json:"url,omitempty"`
	DoneURL string           `json:"doneUrl,omitempty"`
	Cookies []cookieFieldDTO `json:"cookies,omitempty"`
	Fields  []inputFieldDTO  `json:"fields,omitempty"`
}

type cookieFieldDTO struct {
	Name     string `json:"name"`
	Domain   string `json:"domain"`
	Required bool   `json:"required"`
}

type inputFieldDTO struct {
	ID       string   `json:"id"`
	Options  []string `json:"options,omitempty"`
	Optional bool     `json:"optional"`
}

type output struct {
	mu  sync.Mutex
	enc *json.Encoder
}

func newOutput(w io.Writer) *output { return &output{enc: json.NewEncoder(w)} }

func (o *output) write(r response) {
	o.mu.Lock()
	defer o.mu.Unlock()
	_ = o.enc.Encode(r)
}

func (o *output) event(name string, data any) { o.write(response{Event: name, Data: data}) }
