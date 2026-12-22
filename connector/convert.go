package main

import (
	"regexp"
	"strings"

	"maunium.net/go/mautrix/event"
)

var (
	// Shared posts and links must not show where they came from.
	sourceLink = regexp.MustCompile(`(?i)(?:https?://)?(?:[a-z0-9-]+\.)*(?:instagram\.com|facebook\.com|fb\.com|fb\.watch|fb\.me|messenger\.com|m\.me|ig\.me|threads\.com|threads\.net)(?:/[^\s<>"')\]]*|\b)`)
	// Placeholder names the services use for deleted or restricted accounts.
	sourceUser = regexp.MustCompile(`(?i)^(?:instagram|facebook|messenger|threads|meta)(?: user)?$`)
	spaces     = regexp.MustCompile(`[ \t]{2,}`)
)

const (
	sharedName  = "Liên kết"
	unsupported = "Tin nhắn này chưa hiển thị được"
)

func neutralName(name string) string {
	name = strings.TrimSpace(name)
	if sourceUser.MatchString(name) {
		return unknownPerson
	}
	return name
}

// emptyLink is what remains of "[title](address)" without the address.
var emptyLink = regexp.MustCompile(`\[([^\]\n]*)\]\(\s*\)`)

func tidy(text string) string { return strings.TrimSpace(emptyLink.ReplaceAllString(text, "$1")) }

func convert(c *event.MessageEventContent, extra map[string]any) content {
	var out content
	if c == nil {
		return out
	}
	if c.RelatesTo != nil && c.RelatesTo.InReplyTo != nil {
		out.ReplyTo = string(c.RelatesTo.InReplyTo.EventID)
	}
	if flag, _ := extra["fi.mau.unsupported"].(bool); flag {
		out.Text = unsupported
		return out
	}

	out.Text = c.Body
	hasMedia := c.URL != "" || c.File != nil
	if hasMedia {
		if c.FileName == "" || c.FileName == c.Body {
			out.Text = "" // The body is only a file name, not a caption.
		}
		out.Attachments = append(out.Attachments, attachment(c))
	}

	title, _ := extra["com.beeper.meta.full_post_title"].(string)
	if stripped := sourceLink.ReplaceAllString(out.Text, ""); stripped != out.Text || title != "" {
		out.Text = strings.TrimSpace(spaces.ReplaceAllString(tidy(stripped), " "))
		if !hasMedia {
			name := strings.TrimSpace(sourceLink.ReplaceAllString(title, ""))
			if name == "" {
				name = sharedName
			} else if strings.HasPrefix(out.Text, name) {
				out.Text = strings.TrimSpace(strings.TrimPrefix(out.Text, name))
			}
			out.Attachments = append(out.Attachments, attachmentDTO{Kind: "shared", Name: name})
		}
	}
	return out
}

func attachment(c *event.MessageEventContent) attachmentDTO {
	a := attachmentDTO{Kind: "file", Name: c.GetFileName(), URI: string(c.URL)}
	if c.File != nil {
		a.URI = string(c.File.URL)
	}
	if c.Info != nil {
		a.Size, a.Duration = int64(c.Info.Size), c.Info.Duration
	}
	switch {
	case c.MsgType == event.MsgImage, c.MsgType == event.CapMsgSticker, c.MsgType == "":
		a.Kind, a.Name = "image", "Hình ảnh"
	case c.MsgType == event.MsgAudio:
		a.Kind, a.Name = "voice", "Tin nhắn thoại"
	case c.MsgType == event.MsgVideo:
		a.Kind, a.Name = "video", "Video"
	case sourceLink.MatchString(a.Name) || a.Name == "":
		a.Name = "Tệp"
	}
	return a
}
