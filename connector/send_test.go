package main

import (
	"bytes"
	"context"
	"errors"
	"image"
	"image/color"
	"image/draw"
	"image/png"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/event"
)

func readyChat(t *testing.T) (*fakeNetwork, *client, map[string]any) {
	t.Helper()
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	c.wait("state", func(m map[string]any) bool { return m["state"] == "CONNECTED" })
	net.client.receive("an", "m1", "an", time.Now().Add(-time.Minute), text("alo"))
	return net, c, c.wait("message", withText("alo"))
}

func TestSendsOnceAndRecognizesTheEcho(t *testing.T) {
	net, c, first := readyChat(t)
	chat := first["chat"]
	sent := c.ok(map[string]any{"op": "send", "network": "fake", "chat": chat, "text": " chào An ", "replyTo": first["id"]}).(map[string]any)
	if sent["text"] != "chào An" || sent["isMine"] != true || sent["replyTo"] != first["id"] || net.sent != 1 {
		t.Fatalf("wrong result: %v, sent %d", sent, net.sent)
	}
	if net.last.ReplyTo == nil || net.last.ReplyTo.ID != "m1" || net.last.Portal.ID != "an" {
		t.Fatal("reply or recipient lost on the way")
	}
	// The network also reports the sent message back.
	net.client.receive("an", "sent1", "self", time.Now(), text("chào An"))
	net.client.receive("an", "m2", "an", time.Now(), text("ừ"))
	c.wait("message", withText("ừ"))
	if got := c.messages(chat.(string), "", 50); len(got) != 3 || got[1]["id"] != sent["id"] {
		t.Fatalf("echo became a second message: %v", got)
	}
}

func TestSaysWhetherAFailedMessageMayHaveArrived(t *testing.T) {
	net, c, first := readyChat(t)
	send := func(text string) string {
		_, message := c.call(map[string]any{"op": "send", "network": "fake", "chat": first["chat"], "text": text})
		return message
	}
	net.answer = func() error { return errors.New("connection reset by www.example.com") }
	if message := send("a"); message == "" || strings.HasPrefix(message, "rejected:") {
		t.Fatalf("an unclear result was reported as %q", message)
	}
	net.answer = func() error { return bridgev2.WrapErrorInStatus(errors.New("no")).WithIsCertain(true) }
	if message := send("b"); message != "rejected:refused" {
		t.Fatalf("got %q", message)
	}
	if net.sent != 2 {
		t.Fatalf("tried %d times instead of twice", net.sent)
	}
	if message := send("  "); message != "rejected:empty" {
		t.Fatalf("got %q", message)
	}
	if _, message := c.call(map[string]any{"op": "send", "network": "fake", "chat": "!nope", "text": "x"}); message != "rejected:unknown_chat" {
		t.Fatalf("got %q", message)
	}
	if got := c.messages(first["chat"].(string), "", 50); len(got) != 1 {
		t.Fatalf("a failed message was stored: %v", got)
	}
}

func TestSendsFiles(t *testing.T) {
	net, c, first := readyChat(t)
	picture := "\x89PNG\r\n\x1a\n" + strings.Repeat("x", 100)
	write := func(name, data string) string {
		path := filepath.Join(t.TempDir(), name)
		if err := os.WriteFile(path, []byte(data), 0o600); err != nil {
			t.Fatal(err)
		}
		return path
	}
	send := func(path string) (any, string) {
		return c.call(map[string]any{"op": "send", "network": "fake", "chat": first["chat"], "path": path})
	}
	result, message := send(write("mèo.png", picture))
	if message != "" {
		t.Fatal(message)
	}
	shown := result.(map[string]any)["attachments"].([]any)[0].(map[string]any)
	if string(net.data) != picture || net.last.Content.MsgType != event.MsgImage || shown["kind"] != "image" || shown["path"] == nil {
		t.Fatalf("wrong file: %v %v", net.last.Content, shown)
	}
	for path, want := range map[string]string{
		write("to.png", picture+strings.Repeat("x", 2000)): "rejected:too_large",
		write("a.exe", "MZ\x00\x01"):                       "rejected:unsupported",
		write("rỗng.png", ""):                              "rejected:unreadable",
		filepath.Join(t.TempDir(), "không có.png"):         "rejected:unreadable",
	} {
		if _, message := send(path); message != want {
			t.Errorf("%s: got %q, want %q", filepath.Base(path), message, want)
		}
	}
	if net.sent != 1 {
		t.Fatalf("sent %d", net.sent)
	}
}

func TestReactsAndTakesItBack(t *testing.T) {
	net, c, first := readyChat(t)
	react := func(emoji string) {
		c.ok(map[string]any{"op": "react", "network": "fake", "chat": first["chat"], "message": first["id"], "emoji": emoji})
	}
	mine := func() []any {
		list, _ := c.messages(first["chat"].(string), "", 1)[0]["reactions"].([]any)
		return list
	}
	react("❤️")
	react("😂")
	if got := mine(); len(got) != 1 || got[0].(map[string]any)["emoji"] != "😂" || got[0].(map[string]any)["isMine"] != true {
		t.Fatalf("wrong reactions: %v", got)
	}
	react("")
	if got := mine(); len(got) != 0 || net.sent != 3 {
		t.Fatalf("reaction still there: %v, sent %d", got, net.sent)
	}
	react("") // Nothing to remove.
	if net.sent != 3 {
		t.Fatal("removed twice")
	}
}

func TestShowsPicturesOfPeopleAndGroups(t *testing.T) {
	net, c, first := readyChat(t)
	read := func(path any) string {
		data, _ := os.ReadFile(path.(string))
		return string(data)
	}
	chat := c.wait("chat", func(m map[string]any) bool { return m["avatar"] != nil })
	if read(chat["avatar"]) != "face of an" {
		t.Fatalf("wrong picture: %v", chat)
	}
	if got := c.messages(first["chat"].(string), "", 1); read(got[0]["senderAvatar"]) != "face of an" {
		t.Fatalf("no picture next to the message: %v", got)
	}
	net.client.receive("group", "g1", "chi", time.Now(), text("cả nhà ơi"))
	group := c.wait("chat", func(m map[string]any) bool { return m["isGroup"] == true && m["avatar"] != nil })
	if read(group["avatar"]) != "group picture" {
		t.Fatalf("wrong group picture: %v", group)
	}
}

func TestNamesTheSenderAndMentionsInGroups(t *testing.T) {
	net, c, _ := readyChat(t)
	net.client.receive("group", "g1", "chi", time.Now(), text("hỏi @An Nguyễn nhé, @An Nguyễnn thì không"))
	message := c.wait("message", func(m map[string]any) bool { return m["sender"] == "Chi Lê" })
	if got, _ := message["mentions"].([]any); len(got) != 1 || got[0] != "@An Nguyễn" {
		t.Fatalf("wrong mentions: %v", message)
	}
	c.wait("chat", func(m map[string]any) bool { return m["isGroup"] == true && m["previewSender"] == "Chi Lê" })
	// In a chat with one person it is clear who wrote.
	c.wait("chat", func(m map[string]any) bool {
		return m["isGroup"] == false && m["preview"] == "alo" && m["previewSender"] == nil
	})
}

// Signing out deletes the pictures, so they must be fetched again afterwards.
func TestPicturesComeBackAfterSigningInAgain(t *testing.T) {
	net, c, _ := readyChat(t)
	c.wait("chat", func(m map[string]any) bool { return m["avatar"] != nil })
	c.ok(map[string]any{"op": "logout", "network": "fake"})
	c.signIn()
	net.client.receive("an", "m9", "an", time.Now(), text("alo"))
	c.wait("chat", func(m map[string]any) bool {
		path, _ := m["avatar"].(string)
		data, _ := os.ReadFile(path) // Older events name a deleted file.
		return string(data) == "face of an"
	})
}

// Two networks are open at once, and signing out of one must leave the other alone.
func TestSigningOutKeepsPicturesOfTheOtherNetwork(t *testing.T) {
	net, other := &fakeNetwork{}, &fakeNetwork{}
	second := other.describe()
	second.ID = "other"
	c := open(t, tempDir(t), net.describe(), second)
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("alo"))
	path := c.wait("chat", func(m map[string]any) bool { return m["avatar"] != nil })["avatar"].(string)
	c.ok(map[string]any{"op": "logout", "network": "other"})
	if data, err := os.ReadFile(path); err != nil || string(data) != "face of an" {
		t.Fatalf("picture lost: %q %v", data, err)
	}
}

// Before, all networks kept their pictures in one folder.
func TestMovesPicturesOutOfTheSharedFolder(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("alo"))
	path := c.wait("chat", func(m map[string]any) bool { return m["avatar"] != nil })["avatar"].(string)
	c.close()
	shared := filepath.Join(dir, "media", filepath.Base(path))
	if err := os.Rename(path, shared); err != nil {
		t.Fatal(err)
	}
	unknown := filepath.Join(dir, "media", "unknown")
	if err := os.WriteFile(unknown, []byte("x"), 0o600); err != nil {
		t.Fatal(err)
	}
	open(t, dir, (&fakeNetwork{}).describe())
	if data, err := os.ReadFile(path); err != nil || string(data) != "face of an" {
		t.Fatalf("not moved: %q %v", data, err)
	}
	for _, old := range []string{shared, unknown} {
		if _, err := os.Stat(old); !os.IsNotExist(err) {
			t.Fatalf("left behind: %v", err)
		}
	}
}

// One of the networks says nothing about a single person, only about everyone in a chat.
func TestLostPicturesComeBackWithTheChat(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{quiet: true}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("alo"))
	shows := func(face string) func(map[string]any) bool {
		return func(m map[string]any) bool {
			path, _ := m["avatar"].(string)
			data, _ := os.ReadFile(path)
			return string(data) == face
		}
	}
	c.wait("chat", shows("face of an"))
	c.wait("me", shows("face of self"))
	c.close()
	if err := os.RemoveAll(filepath.Join(dir, "media")); err != nil {
		t.Fatal(err)
	}
	c = open(t, dir, (&fakeNetwork{quiet: true}).describe())
	c.wait("chat", shows("face of an"))
	c.wait("me", shows("face of self"))
}

func TestLostGroupPicturesComeBack(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("group", "g1", "an", time.Now(), text("alo"))
	isGroupPicture := func(m map[string]any) bool {
		path, _ := m["avatar"].(string)
		data, _ := os.ReadFile(path)
		return string(data) == "group picture"
	}
	path := c.wait("chat", isGroupPicture)["avatar"].(string)
	c.close()
	if err := os.Remove(path); err != nil {
		t.Fatal(err)
	}
	c = open(t, dir, (&fakeNetwork{}).describe())
	c.wait("chat", isGroupPicture)
}

func TestShowsMyOwnPicture(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	network := func() map[string]any { return c.ok(map[string]any{"op": "networks"}).([]any)[0].(map[string]any) }
	mine := func(m map[string]any) bool {
		path, _ := m["avatar"].(string)
		data, _ := os.ReadFile(path)
		return string(data) == "face of self"
	}
	if network()["avatar"] != nil {
		t.Fatal("a picture without an account")
	}
	c.signIn()
	if got := c.wait("me", mine); got["network"] != "fake" {
		t.Fatalf("wrong network: %v", got)
	}
	c.close()

	c = open(t, dir, (&fakeNetwork{}).describe())
	if !mine(network()) {
		t.Fatal("not there right after starting")
	}
	c.ok(map[string]any{"op": "logout", "network": "fake"})
	if network()["avatar"] != nil {
		t.Fatal("still there after signing out")
	}
	c.signIn() // Pictures must still work without a restart.
	c.wait("me", mine)
}

// Storage written before pictures were kept must get them without signing in again.
func TestAddsPicturesToOlderStorage(t *testing.T) {
	dir := tempDir(t)
	net := &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	net.client.receive("an", "m1", "an", time.Now(), text("alo"))
	chat := c.wait("chat", func(m map[string]any) bool { return m["avatar"] != nil })
	for _, query := range []string{"ALTER TABLE tl_person DROP COLUMN avatar", "ALTER TABLE tl_chat DROP COLUMN avatar"} {
		if _, err := net.bridge.DB.Exec(context.Background(), query); err != nil {
			t.Fatal(err)
		}
	}
	c.close()
	again := &fakeNetwork{}
	c = open(t, dir, again.describe())
	// Without opening the chat.
	c.wait("chat", func(m map[string]any) bool { return m["id"] == chat["id"] && m["avatar"] != nil })
	time.Sleep(400 * time.Millisecond)
	if n := again.asked.Load(); n != 2 { // Once for the other person and once for the user.
		t.Fatalf("asked the network %d times", n)
	}
}

func TestCombinesFacesForGroupsWithoutAPicture(t *testing.T) {
	face := func(c color.Color) []byte {
		img := image.NewRGBA(image.Rect(0, 0, 60, 90))
		draw.Draw(img, img.Bounds(), image.NewUniform(c), image.Point{}, draw.Src)
		var data bytes.Buffer
		_ = png.Encode(&data, img)
		return data.Bytes()
	}
	red, blue := color.RGBA{255, 0, 0, 255}, color.RGBA{0, 0, 255, 255}
	net := &fakeNetwork{faces: map[networkid.UserID][]byte{"an": face(red), "chi": face(blue)}}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	net.client.receive("plain", "p1", "chi", time.Now(), text("cả nhà ơi"))
	group := c.wait("chat", func(m map[string]any) bool { return m["isGroup"] == true && m["avatar"] != nil })
	file, err := os.Open(group["avatar"].(string))
	if err != nil {
		t.Fatal(err)
	}
	defer file.Close()
	img, err := png.Decode(file)
	if err != nil {
		t.Fatal(err)
	}
	size := img.Bounds().Dx()
	left, right := color.RGBAModel.Convert(img.At(size/4, size/2)), color.RGBAModel.Convert(img.At(size*3/4, size/2))
	if left == right || (left != red && left != blue) || (right != red && right != blue) {
		t.Fatalf("wrong faces: %v %v", left, right)
	}
}

func TestOpensVideosWithAnExtension(t *testing.T) {
	net, c, _ := readyChat(t)
	uri, err := net.bridge.Matrix.GenerateContentURI(context.Background(), networkid.MediaID("clip"))
	if err != nil {
		t.Fatal(err)
	}
	net.client.receive("an", "v1", "an", time.Now(), &bridgev2.ConvertedMessage{Parts: []*bridgev2.ConvertedMessagePart{{
		Type: event.EventMessage, Content: &event.MessageEventContent{MsgType: event.MsgVideo, Body: "clip.mp4", URL: uri},
	}}})
	video := c.wait("message", func(m map[string]any) bool { return m["attachments"] != nil })["attachments"].([]any)[0].(map[string]any)
	if video["kind"] != "video" || video["path"] != nil {
		t.Fatalf("wrong attachment: %v", video)
	}
	path := c.ok(map[string]any{"op": "media", "network": "fake", "uri": video["uri"]}).(string)
	if data, err := os.ReadFile(path); err != nil || string(data) != "picture clip" {
		t.Fatalf("wrong file: %q %v", data, err)
	}
	mp4 := filepath.Join(t.TempDir(), "x")
	if err := os.WriteFile(mp4, []byte("\x00\x00\x00\x18ftypisom\x00\x00\x00\x00isommp42"), 0o600); err != nil {
		t.Fatal(err)
	}
	if kind := fileType(mp4, ""); extensions[kind] != ".mp4" {
		t.Fatalf("mp4 seen as %q", kind)
	}
}
