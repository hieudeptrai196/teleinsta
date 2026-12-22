package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"io"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/bridgev2/simplevent"
	"maunium.net/go/mautrix/event"
)

var testKey = strings.Repeat("0123456789abcdef", 4)

// client drives the program the way the app does: only through its input and output.
type client struct {
	t      *testing.T
	in     io.WriteCloser
	lines  chan map[string]any
	done   chan error
	nextID float64
	events []map[string]any
}

func open(t *testing.T, dir string, nets ...network) *client {
	t.Helper()
	inR, inW := io.Pipe()
	outR, outW := io.Pipe()
	c := &client{t: t, in: inW, lines: make(chan map[string]any, 1000), done: make(chan error, 1)}
	go func() {
		c.done <- run(context.Background(), inR, outW, nets)
		_ = outW.Close()
	}()
	go func() {
		lines := bufio.NewScanner(outR)
		lines.Buffer(nil, 1<<24)
		for lines.Scan() {
			var line map[string]any
			if json.Unmarshal(lines.Bytes(), &line) != nil {
				line = map[string]any{"event": "garbage"}
			}
			c.lines <- line
		}
		close(c.lines)
	}()
	c.ok(map[string]any{"op": "init", "dir": dir, "key": testKey})
	t.Cleanup(c.close)
	return c
}

// tempDir is t.TempDir, but Windows may need a moment to let go of the storage files.
func tempDir(t *testing.T) string {
	t.Helper()
	dir, err := os.MkdirTemp("", "teleinsta-link-")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() {
		for range 50 {
			if err = os.RemoveAll(dir); err == nil {
				return
			}
			time.Sleep(100 * time.Millisecond)
		}
		t.Errorf("storage still in use: %v", err)
	})
	return dir
}

func (c *client) close() {
	_ = c.in.Close()
	select {
	case <-c.done:
	case <-time.After(15 * time.Second):
		c.t.Error("did not stop when its input closed")
	}
	c.done <- nil // closing twice is fine
}

func (c *client) call(req map[string]any) (any, string) {
	c.t.Helper()
	c.nextID++
	req["id"] = c.nextID
	data, _ := json.Marshal(req)
	if _, err := c.in.Write(append(data, '\n')); err != nil {
		c.t.Fatal(err)
	}
	timeout := time.After(20 * time.Second)
	for {
		select {
		case line, open := <-c.lines:
			if !open {
				c.t.Fatal("closed while waiting for an answer")
			}
			if line["id"] == c.nextID {
				message, _ := line["error"].(string)
				return line["result"], message
			}
			c.events = append(c.events, line)
		case <-timeout:
			c.t.Fatalf("no answer to %v", req["op"])
		}
	}
}

func (c *client) ok(req map[string]any) any {
	c.t.Helper()
	result, message := c.call(req)
	if message != "" {
		c.t.Fatalf("%v failed: %s", req["op"], message)
	}
	return result
}

// wait returns the first event that matches, including ones that already arrived.
func (c *client) wait(name string, match func(map[string]any) bool) map[string]any {
	c.t.Helper()
	timeout := time.After(15 * time.Second)
	for {
		for i, line := range c.events {
			data, _ := line["data"].(map[string]any)
			if line["event"] == name && match(data) {
				c.events = append(c.events[:i:i], c.events[i+1:]...)
				return data
			}
		}
		select {
		case line, open := <-c.lines:
			if !open {
				c.t.Fatal("closed while waiting for an event")
			}
			c.events = append(c.events, line)
		case <-timeout:
			c.t.Fatalf("no matching %q event", name)
		}
	}
}

func (c *client) signIn() {
	c.t.Helper()
	step := c.ok(map[string]any{"op": "login", "network": "fake"}).(map[string]any)
	if step["type"] != "browser" || step["url"] != "https://example.test/" || step["doneUrl"] == "" {
		c.t.Fatalf("unexpected first step %v", step)
	}
	step = c.ok(map[string]any{"op": "submit", "network": "fake", "values": map[string]string{"session": "secret-cookie"}}).(map[string]any)
	if step["type"] != "done" {
		c.t.Fatalf("unexpected last step %v", step)
	}
}

func (c *client) messages(chat, before string, limit int) []map[string]any {
	c.t.Helper()
	var result []map[string]any
	for _, m := range c.ok(map[string]any{"op": "messages", "network": "fake", "chat": chat, "before": before, "limit": limit}).([]any) {
		result = append(result, m.(map[string]any))
	}
	return result
}

func withText(text string) func(map[string]any) bool {
	return func(m map[string]any) bool { return m["text"] == text }
}

func TestReceivesMessagesAndNames(t *testing.T) {
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	now := time.Now()
	net.client.receive("an", "m1", "an", now, text("Chào Bình"))
	first := c.wait("message", withText("Chào Bình"))
	if first["sender"] != "An Nguyễn" || first["isMine"] != false {
		t.Fatalf("wrong sender: %v", first)
	}
	chat := c.wait("chat", func(m map[string]any) bool { return m["preview"] == "Chào Bình" })
	if chat["title"] != "An Nguyễn" || chat["isGroup"] != false || chat["unread"] != 1.0 || chat["networkName"] != "Fake" {
		t.Fatalf("wrong chat: %v", chat)
	}

	// The same message again must not create a second one.
	net.client.receive("an", "m1", "an", now, text("Chào Bình"))
	net.client.receive("an", "m2", "self", now.Add(time.Second), text("Chào An"))
	if mine := c.wait("message", withText("Chào An")); mine["isMine"] != true {
		t.Fatalf("own message not recognized: %v", mine)
	}
	if got := c.messages(chat["id"].(string), "", 50); len(got) != 2 || got[0]["text"] != "Chào Bình" {
		t.Fatalf("wrong history: %v", got)
	}
	chat = c.wait("chat", func(m map[string]any) bool { return m["preview"] == "Chào An" })
	if chat["unread"] != 0.0 || chat["previewIsMine"] != true {
		t.Fatalf("answering elsewhere must clear unread: %v", chat)
	}

	net.client.receive("group", "g1", "chi", now, text("Đi đâu đây?"))
	group := c.wait("chat", func(m map[string]any) bool { return m["preview"] == "Đi đâu đây?" })
	if group["title"] != "Nhóm du lịch" || group["isGroup"] != true || group["members"] != 3.0 {
		t.Fatalf("wrong group: %v", group)
	}
}

func TestReactionsEditsRepliesAndRemovals(t *testing.T) {
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	now := time.Now()
	net.client.receive("an", "m1", "an", now, text("gốc"))
	original := c.wait("message", withText("gốc"))

	reply := text("trả lời")
	reply.ReplyTo = &networkid.MessageOptionalPartID{MessageID: "m1"}
	net.client.receive("an", "m2", "an", now.Add(time.Second), reply)
	if got := c.wait("message", withText("trả lời")); got["replyTo"] != original["id"] {
		t.Fatalf("reply not linked: %v", got)
	}

	net.client.login.QueueRemoteEvent(&simplevent.Reaction{
		EventMeta: net.client.meta(bridgev2.RemoteEventReaction, "an", "self", now.Add(2*time.Second)), TargetMessage: "m1", Emoji: "❤️",
	})
	reacted := c.wait("message", func(m map[string]any) bool { return m["reactions"] != nil })
	reaction := reacted["reactions"].([]any)[0].(map[string]any)
	if reacted["id"] != original["id"] || reaction["isMine"] != true || reaction["count"] != 1.0 || !strings.HasPrefix(reaction["emoji"].(string), "❤") {
		t.Fatalf("wrong reaction: %v", reacted)
	}
	net.client.login.QueueRemoteEvent(&simplevent.Reaction{
		EventMeta: net.client.meta(bridgev2.RemoteEventReactionRemove, "an", "self", now.Add(3*time.Second)), TargetMessage: "m1",
	})
	c.wait("message", func(m map[string]any) bool { return m["id"] == original["id"] && m["reactions"] == nil })

	net.client.login.QueueRemoteEvent(&simplevent.MessageRemove{
		EventMeta: net.client.meta(bridgev2.RemoteEventMessageRemove, "an", "an", now.Add(4*time.Second)), TargetMessage: "m1",
	})
	c.wait("removed", func(m map[string]any) bool { return m["message"] == original["id"] })
	if got := c.messages(original["chat"].(string), "", 50); len(got) != 1 {
		t.Fatalf("removed message still there: %v", got)
	}
}

func TestLoadsOlderHistoryInOrder(t *testing.T) {
	net := &fakeNetwork{history: 100}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	net.client.login.QueueRemoteEvent(&simplevent.ChatResync{
		EventMeta: net.client.meta(bridgev2.RemoteEventChatResync, "an", "an", start), LatestMessageTS: start.Add(100 * time.Minute),
	})
	chat := c.wait("chat", func(m map[string]any) bool { return m["preview"] == "tin 100" })["id"].(string)

	var all []string
	before := ""
	for {
		page := c.messages(chat, before, 30)
		if len(page) == 0 {
			break
		}
		var texts []string
		for _, m := range page {
			texts = append(texts, m["text"].(string))
		}
		all = append(texts, all...)
		before = page[0]["id"].(string)
	}
	if len(all) != 100 || all[0] != "tin 1" || all[99] != "tin 100" {
		t.Fatalf("got %d messages, first %q", len(all), all[0])
	}
}

// A chat that has only just got a message must not look as if that was all.
func TestFillsUpAShortChat(t *testing.T) {
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("mới"))
	chat := c.wait("message", withText("mới"))["chat"].(string)
	net.history = 5
	if got := c.messages(chat, "", 30); len(got) != 1 {
		t.Fatalf("must open at once, got %d", len(got))
	}
	c.wait("message", withText("tin 1"))
	c.wait("message", withText("tin 5"))
}

// The app only asks once, so what arrives after the answer has to be reported.
func TestReportsHistoryThatArrivesLate(t *testing.T) {
	net := &fakeNetwork{slow: time.Second}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	net.client.login.QueueRemoteEvent(&simplevent.ChatResync{
		EventMeta: net.client.meta(bridgev2.RemoteEventChatResync, "an", "an", start), LatestMessageTS: start,
	})
	chat := c.wait("chat", func(map[string]any) bool { return true })["id"].(string)
	net.history = 5
	if got := c.messages(chat, "", 30); len(got) != 0 {
		t.Fatalf("got %d messages already", len(got))
	}
	c.wait("message", withText("tin 1"))
	c.wait("message", withText("tin 5"))
}

func TestRestoresHistoryWithoutSigningInAgain(t *testing.T) {
	net := &fakeNetwork{}
	net.skipped.Store(true)
	c := open(t, tempDir(t), net.describe())
	history := func() any {
		return c.ok(map[string]any{"op": "networks"}).([]any)[0].(map[string]any)["history"]
	}
	if _, message := c.call(map[string]any{"op": "restore", "network": "fake"}); message == "" {
		t.Fatal("restored without an account")
	}
	c.signIn()
	c.wait("state", func(m map[string]any) bool { return m["history"] == "skipped" })
	if history() != "skipped" {
		t.Fatalf("wrong state: %v", history())
	}
	if step := c.ok(map[string]any{"op": "restore", "network": "fake"}).(map[string]any); step["type"] != "input" {
		t.Fatalf("unexpected step: %v", step)
	}
	step := c.ok(map[string]any{"op": "submit", "network": "fake", "values": map[string]string{"_form": "1", "pin": "123456"}}).(map[string]any)
	if step["type"] != "done" || history() != "restored" {
		t.Fatalf("not restored: %v %v", step, history())
	}
}

func TestReportsMessagesMissedWhileOffline(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now().Add(-time.Hour), text("trước khi tắt"))
	c.wait("message", withText("trước khi tắt"))
	for saved := 0; saved == 0; time.Sleep(10 * time.Millisecond) {
		if err := net.bridge.DB.QueryRow(context.Background(), "SELECT COUNT(*) FROM message").Scan(&saved); err != nil {
			t.Fatal(err)
		}
	}
	c.close()

	net = &fakeNetwork{missed: 2}
	c = open(t, dir, net.describe())
	c.wait("state", func(m map[string]any) bool { return m["network"] == "fake" })
	net.client.login.QueueRemoteEvent(&simplevent.ChatResync{
		EventMeta: net.client.meta(bridgev2.RemoteEventChatResync, "an", "an", time.Now()), LatestMessageTS: time.Now(),
	})
	c.wait("message", withText("bị lỡ 1"))
	c.wait("message", withText("bị lỡ 2"))
	if chat := c.wait("chat", func(m map[string]any) bool { return m["preview"] == "bị lỡ 2" }); chat["unread"] != 3.0 {
		t.Fatalf("wrong unread count: %v", chat)
	}
}

func TestDownloadsPicturesWhenShown(t *testing.T) {
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	uri, err := net.bridge.Matrix.GenerateContentURI(context.Background(), networkid.MediaID("cat"))
	if err != nil {
		t.Fatal(err)
	}
	net.client.receive("an", "p1", "an", time.Now(), &bridgev2.ConvertedMessage{Parts: []*bridgev2.ConvertedMessagePart{{
		Type: event.EventMessage, Content: &event.MessageEventContent{MsgType: event.MsgImage, Body: "cat.jpg", URL: uri},
	}}})
	shown := c.wait("message", func(m map[string]any) bool {
		list, _ := m["attachments"].([]any)
		return len(list) == 1 && list[0].(map[string]any)["path"] != nil
	})
	if shown["text"] != "" {
		t.Fatalf("file name shown as a caption: %v", shown)
	}
	data, err := os.ReadFile(shown["attachments"].([]any)[0].(map[string]any)["path"].(string))
	if err != nil || string(data) != "picture cat" {
		t.Fatalf("wrong picture: %q %v", data, err)
	}
}

func TestKeepsSessionEncryptedAcrossRestarts(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("noi-dung-rieng-tu"))
	c.wait("message", withText("noi-dung-rieng-tu"))
	c.close()

	files, _ := filepath.Glob(filepath.Join(dir, "fake.db*"))
	if len(files) == 0 {
		t.Fatal("no storage file")
	}
	for _, file := range files {
		data, err := os.ReadFile(file)
		if err != nil {
			t.Fatal(err)
		}
		for _, secret := range []string{"SQLite format", "noi-dung-rieng-tu", "tl_message"} {
			if bytes.Contains(data, []byte(secret)) {
				t.Fatalf("%s contains %q in the clear", filepath.Base(file), secret)
			}
		}
	}
	// A wrong key must be refused, and must not damage what is there.
	if db, err := openEncrypted(filepath.Join(dir, "fake.db"), strings.Repeat("ff", 32)); err == nil {
		_ = db.Close()
		t.Fatal("opened with the wrong key")
	}

	again := open(t, dir, (&fakeNetwork{}).describe())
	list := again.ok(map[string]any{"op": "networks"}).([]any)
	if list[0].(map[string]any)["signedIn"] != true {
		t.Fatal("session lost after a restart")
	}
	if chats := again.ok(map[string]any{"op": "chats"}).([]any); len(chats) != 1 {
		t.Fatalf("chats lost after a restart: %v", chats)
	}
}

func TestSignOutDeletesEverything(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("xin chào"))
	c.wait("message", withText("xin chào"))
	c.ok(map[string]any{"op": "logout", "network": "fake"})
	if chats := c.ok(map[string]any{"op": "chats"}).([]any); len(chats) != 0 {
		t.Fatalf("chats left: %v", chats)
	}
	if list := c.ok(map[string]any{"op": "networks"}).([]any); list[0].(map[string]any)["signedIn"] != false {
		t.Fatal("still signed in")
	}
	var left int
	if err := net.bridge.DB.QueryRow(context.Background(), "SELECT COUNT(*) FROM tl_message").Scan(&left); err != nil || left != 0 {
		t.Fatalf("%d messages left, %v", left, err)
	}
	// Signing in again must work without a restart.
	c.signIn()
	net.client.receive("an", "m2", "an", time.Now(), text("lại đây"))
	c.wait("message", withText("lại đây"))
}

func TestReadingNeverReachesTheOtherSide(t *testing.T) {
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now().Add(-time.Second), text("xem chưa?"))
	chat := c.wait("chat", func(m map[string]any) bool { return m["unread"] == 1.0 })
	c.ok(map[string]any{"op": "read", "network": "fake", "chat": chat["id"]})
	c.wait("chat", func(m map[string]any) bool { return m["unread"] == 0.0 })
	for _, op := range []string{"send", "react"} {
		if _, message := c.call(map[string]any{"op": op, "network": "fake", "chat": chat["id"]}); message == "" {
			t.Fatalf("%s was accepted", op)
		}
	}
	if net.sent != 0 || net.reads != 0 {
		t.Fatalf("%d things and %d read receipts were sent", net.sent, net.reads)
	}
}

// The real services are only started, never contacted: that needs an account.
func TestRealNetworksOfferTheirSignInPage(t *testing.T) {
	c := open(t, tempDir(t), networks...)
	want := map[string]string{"messenger": "https://www.facebook.com/", "instagram": "https://www.instagram.com/accounts/login/"}
	for id, url := range want {
		step := c.ok(map[string]any{"op": "login", "network": id}).(map[string]any)
		if step["type"] != "browser" || step["url"] != url || step["doneUrl"] == nil || len(step["cookies"].([]any)) < 3 {
			t.Fatalf("%s: unexpected step %v", id, step)
		}
	}
}

func TestHidesWhereSharedContentCameFrom(t *testing.T) {
	cases := []struct {
		name, body string
		extra      map[string]any
		text, card string
	}{
		{"plain", "Ăn gì chưa?", nil, "Ăn gì chưa?", ""},
		{"other link", "xem https://example.com/a nhé", nil, "xem https://example.com/a nhé", ""},
		{"post", "Xem nè https://www.instagram.com/p/abc123/?igsh=x", nil, "Xem nè", sharedName},
		{"titled post", "Mèo ngủ\nhttps://www.instagram.com/reel/abc", map[string]any{"com.beeper.meta.full_post_title": "Mèo ngủ"}, "", "Mèo ngủ"},
		{"short link", "https://fb.watch/xyz", nil, "", sharedName},
		{"link text", "[](https://www.instagram.com/p/abc123/)", nil, "", sharedName},
		{"titled link", "[Mèo ngủ](https://www.instagram.com/p/abc123/) nè", nil, "Mèo ngủ nè", sharedName},
		{"unsupported", "Open Instagram to view", map[string]any{"fi.mau.unsupported": true}, unsupported, ""},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got := convert(&event.MessageEventContent{MsgType: event.MsgText, Body: tc.body}, tc.extra)
			card := ""
			if len(got.Attachments) > 0 {
				card = got.Attachments[0].Name
			}
			if got.Text != tc.text || card != tc.card {
				t.Fatalf("got text %q card %q", got.Text, card)
			}
		})
	}
	if neutralName("Instagram User") != unknownPerson || neutralName("Facebook user") != unknownPerson || neutralName("Meta Trần") != "Meta Trần" {
		t.Fatal("placeholder names are not neutral")
	}
}
