package main

import (
	"context"
	"testing"
	"time"

	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/bridgev2/simplevent"
)

func (c *fakeClient) seen(chat string, by networkid.UserID, upTo time.Time) {
	c.login.QueueRemoteEvent(&simplevent.Receipt{EventMeta: c.meta(bridgev2.RemoteEventReadReceipt, chat, by, time.Now()), ReadUpTo: upTo})
}

func TestShowsWhenMyMessagesWereSeen(t *testing.T) {
	net := &fakeNetwork{}
	c := open(t, tempDir(t), net.describe())
	c.signIn()
	now := time.Now().Add(-time.Hour)
	net.client.receive("an", "m1", "an", now, text("ăn chưa?"))
	net.client.receive("an", "m2", "self", now.Add(time.Minute), text("rồi"))
	net.client.receive("an", "m3", "self", now.Add(2*time.Minute), text("còn bạn?"))
	first := c.wait("message", withText("rồi"))
	second := c.wait("message", withText("còn bạn?"))
	if first["seen"] != nil || second["seen"] != nil {
		t.Fatal("seen before anyone looked")
	}
	chat := first["chat"].(string)
	seen := func() (result []any) {
		for _, m := range c.messages(chat, "", 50) {
			result = append(result, m["seen"])
		}
		return result
	}

	// Reading my own chat on another device says nothing about the other person.
	net.client.seen("an", "self", now.Add(2*time.Minute))
	net.client.seen("an", "an", now.Add(90*time.Second))
	c.wait("message", func(m map[string]any) bool { return m["id"] == first["id"] && m["seen"] == true })
	if got := seen(); got[0] != nil || got[1] != true || got[2] != nil {
		t.Fatalf("wrong messages are seen: %v", got)
	}

	net.client.seen("an", "an", now.Add(2*time.Minute))
	c.wait("message", func(m map[string]any) bool { return m["id"] == second["id"] && m["seen"] == true })
	c.wait("chat", func(m map[string]any) bool { return m["preview"] == "còn bạn?" && m["previewSeen"] == true })

	// A late, older report changes nothing, and a new message starts unseen.
	net.client.seen("an", "an", now.Add(time.Minute))
	net.client.receive("an", "m4", "self", now.Add(3*time.Minute), text("alo"))
	third := c.wait("message", withText("alo"))
	if got := seen(); got[2] != true || got[3] != nil {
		t.Fatalf("wrong messages are seen: %v", got)
	}

	// Whoever answers has read what came before.
	net.client.receive("an", "m5", "an", now.Add(4*time.Minute), text("đây"))
	c.wait("message", func(m map[string]any) bool { return m["id"] == third["id"] && m["seen"] == true })
	if net.reads != 0 {
		t.Fatal("the other side was told something")
	}
}

func TestOlderStorageKnowsWhatWasAnswered(t *testing.T) {
	dir, net := tempDir(t), &fakeNetwork{}
	c := open(t, dir, net.describe())
	c.signIn()
	now := time.Now().Add(-time.Hour)
	net.client.receive("an", "m1", "self", now, text("một"))
	net.client.receive("an", "m2", "an", now.Add(time.Minute), text("hai"))
	net.client.receive("an", "m3", "self", now.Add(2*time.Minute), text("ba"))
	chat := c.wait("message", withText("ba"))["chat"].(string)
	if _, err := net.bridge.DB.Exec(context.Background(), "ALTER TABLE tl_chat DROP COLUMN seen_until"); err != nil {
		t.Fatal(err)
	}
	c.close()
	c = open(t, dir, (&fakeNetwork{}).describe())
	if got := c.messages(chat, "", 50); got[0]["seen"] != true || got[1]["seen"] != nil || got[2]["seen"] != nil {
		t.Fatalf("wrong messages are seen: %v", got)
	}
}
