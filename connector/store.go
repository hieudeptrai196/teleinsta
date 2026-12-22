package main

import (
	"context"
	"crypto/hmac"
	"crypto/sha256"
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"net/url"
	"os"
	"path/filepath"
	"slices"
	"sort"
	"strings"
	"unicode"
	"unicode/utf8"

	"github.com/ncruces/go-sqlite3/driver"
	_ "github.com/ncruces/go-sqlite3/vfs/adiantum"
)

// openEncrypted opens a database whose whole content (session, keys, messages) is encrypted on disk.
func openEncrypted(path, hexKey string) (*sql.DB, error) {
	if len(hexKey) != 64 {
		return nil, errors.New("the storage key must be 32 bytes")
	}
	if err := checkKey(path+".key-check", hexKey); err != nil {
		return nil, err
	}
	uri := "file:" + (&url.URL{Path: filepath.ToSlash(path)}).EscapedPath() + "?" + url.Values{
		"vfs":     {"adiantum"},
		"hexkey":  {hexKey},
		"_txlock": {"immediate"},
		"_pragma": {"temp_store(memory)", "busy_timeout(10000)", "foreign_keys(1)", "journal_mode(wal)", "synchronous(normal)"},
	}.Encode()
	db, err := driver.Open(uri)
	if err != nil {
		return nil, errors.New("could not open the storage")
	}
	db.SetMaxOpenConns(5)
	if err = db.Ping(); err != nil {
		_ = db.Close()
		// The underlying error could contain the key.
		return nil, errors.New("could not open the storage: wrong key or damaged file")
	}
	return db, nil
}

// checkKey refuses a wrong key before the storage is touched: SQLite takes a log it cannot
// decrypt for garbage and throws it away, which would lose recent messages and the session.
func checkKey(path, hexKey string) error {
	mac := hmac.New(sha256.New, []byte(hexKey))
	mac.Write([]byte("teleinsta storage key"))
	want := mac.Sum(nil)
	got, err := os.ReadFile(path)
	if errors.Is(err, os.ErrNotExist) {
		return os.WriteFile(path, want, 0o600)
	} else if err != nil {
		return errors.New("could not check the storage key")
	}
	if !hmac.Equal(got, want) {
		return errors.New("wrong storage key")
	}
	return nil
}

const schema = `
CREATE TABLE IF NOT EXISTS tl_chat (
	id TEXT PRIMARY KEY, name TEXT NOT NULL DEFAULT '', is_group INTEGER NOT NULL, hidden INTEGER NOT NULL,
	last_read INTEGER NOT NULL DEFAULT 0, pinned INTEGER NOT NULL DEFAULT 0, muted_until INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS tl_member (chat TEXT NOT NULL, person TEXT NOT NULL, PRIMARY KEY (chat, person));
CREATE TABLE IF NOT EXISTS tl_person (id TEXT PRIMARY KEY, name TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS tl_message (
	seq INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT NOT NULL UNIQUE, chat TEXT NOT NULL, sent_at INTEGER NOT NULL,
	sender TEXT NOT NULL, content TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS tl_message_chat ON tl_message (chat, sent_at, seq);
CREATE TABLE IF NOT EXISTS tl_reaction (
	id TEXT PRIMARY KEY, chat TEXT NOT NULL, message TEXT NOT NULL, sender TEXT NOT NULL, emoji TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS tl_reaction_message ON tl_reaction (message);
`

// content is the part of a message that is stored as JSON.
type content struct {
	Text        string          `json:"text,omitempty"`
	Attachments []attachmentDTO `json:"attachments,omitempty"`
	ReplyTo     string          `json:"replyTo,omitempty"`
}

type store struct {
	db  *sql.DB
	net network
}

func newStore(ctx context.Context, db *sql.DB, net network) (*store, error) {
	s := &store{db: db, net: net}
	if err := s.exec(ctx, schema); err != nil {
		return nil, err
	}
	if err := s.addAvatars(ctx); err != nil {
		return nil, err
	}
	return s, s.addSeen(ctx)
}

// addSeen upgrades storage from before it was kept how far others have read. Whoever wrote has read what came before.
func (s *store) addSeen(ctx context.Context) error {
	var done bool
	if err := s.db.QueryRowContext(ctx, `SELECT EXISTS (SELECT 1 FROM pragma_table_info('tl_chat') WHERE name='seen_until')`).Scan(&done); err != nil || done {
		return err
	}
	tx, err := s.db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer func() { _ = tx.Rollback() }()
	if _, err = tx.ExecContext(ctx, `ALTER TABLE tl_chat ADD COLUMN seen_until INTEGER NOT NULL DEFAULT 0`); err != nil {
		return err
	}
	if _, err = tx.ExecContext(ctx, `UPDATE tl_chat SET seen_until=COALESCE((SELECT MAX(sent_at) FROM tl_message m WHERE m.chat=tl_chat.id AND m.sender<>?1), 0)`,
		string(me)); err != nil {
		return err
	}
	return tx.Commit()
}

// addAvatars upgrades storage from before pictures of people were kept. The library believes it already
// delivered them, so it has to forget that.
func (s *store) addAvatars(ctx context.Context) error {
	var done bool
	if err := s.db.QueryRowContext(ctx, `SELECT EXISTS (SELECT 1 FROM pragma_table_info('tl_person') WHERE name='avatar')`).Scan(&done); err != nil || done {
		return err
	}
	tx, err := s.db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer func() { _ = tx.Rollback() }()
	queries := []string{
		`ALTER TABLE tl_chat ADD COLUMN avatar TEXT NOT NULL DEFAULT ''`,
		`ALTER TABLE tl_person ADD COLUMN avatar TEXT NOT NULL DEFAULT ''`,
	}
	for _, table := range []string{"ghost", "portal"} {
		var exists bool
		if err = tx.QueryRowContext(ctx, `SELECT EXISTS (SELECT 1 FROM sqlite_master WHERE type='table' AND name=?1)`, table).Scan(&exists); err != nil {
			return err
		} else if exists {
			queries = append(queries, `UPDATE `+table+` SET avatar_id='', avatar_hash='', avatar_mxc='', avatar_set=false`)
		}
	}
	for _, query := range queries {
		if _, err = tx.ExecContext(ctx, query); err != nil {
			return err
		}
	}
	return tx.Commit()
}

func (s *store) avatarOf(ctx context.Context, person string) string {
	var uri string
	_ = s.db.QueryRowContext(ctx, `SELECT avatar FROM tl_person WHERE id=?1`, person).Scan(&uri)
	return uri
}

func (s *store) avatars(ctx context.Context) (map[string]string, error) {
	return s.pairs(ctx, `SELECT id, avatar FROM tl_person WHERE avatar<>''`)
}

func (s *store) pairs(ctx context.Context, query string) (map[string]string, error) {
	rows, err := s.db.QueryContext(ctx, query)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	found := map[string]string{}
	for rows.Next() {
		var key, value string
		if err = rows.Scan(&key, &value); err != nil {
			return nil, err
		}
		found[key] = value
	}
	return found, rows.Err()
}

// media lists the addresses of everything that may have been downloaded.
func (s *store) media(ctx context.Context) ([]string, error) {
	rows, err := s.db.QueryContext(ctx, `SELECT avatar, '' FROM tl_person WHERE avatar<>'' UNION SELECT avatar, '' FROM tl_chat WHERE avatar<>''
		UNION ALL SELECT '', content FROM tl_message WHERE content LIKE '%"attachments"%'`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var found []string
	for rows.Next() {
		var uri, raw string
		if err = rows.Scan(&uri, &raw); err != nil {
			return nil, err
		}
		if uri != "" {
			found = append(found, uri)
			continue
		}
		var c content
		if err = json.Unmarshal([]byte(raw), &c); err != nil {
			return nil, err
		}
		for _, a := range c.Attachments {
			if a.URI != "" {
				found = append(found, a.URI)
			}
		}
	}
	return found, rows.Err()
}

// groupPictures returns the pictures that groups got from the network, by chat.
func (s *store) groupPictures(ctx context.Context) (map[string]string, error) {
	return s.pairs(ctx, `SELECT id, avatar FROM tl_chat WHERE is_group AND avatar<>'' AND avatar NOT LIKE 'combined:%'`)
}

func (s *store) directChatsWith(ctx context.Context, person string) ([]string, error) {
	rows, err := s.db.QueryContext(ctx, `SELECT c.id FROM tl_chat c JOIN tl_member m ON m.chat=c.id WHERE m.person=?1 AND c.is_group=0 AND c.hidden=0`, person)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var chats []string
	for rows.Next() {
		var chat string
		if err = rows.Scan(&chat); err != nil {
			return nil, err
		}
		chats = append(chats, chat)
	}
	return chats, rows.Err()
}

func (s *store) myReaction(ctx context.Context, message string) (string, error) {
	var reaction string
	err := s.db.QueryRowContext(ctx, `SELECT id FROM tl_reaction WHERE message=?1 AND sender=?2 LIMIT 1`, message, string(me)).Scan(&reaction)
	if errors.Is(err, sql.ErrNoRows) {
		return "", nil
	}
	return reaction, err
}

func (s *store) exec(ctx context.Context, query string, args ...any) error {
	_, err := s.db.ExecContext(ctx, query, args...)
	return err
}

func (s *store) putChat(ctx context.Context, id string, isGroup, hidden bool) error {
	return s.exec(ctx, `INSERT INTO tl_chat (id, is_group, hidden) VALUES (?1, ?2, ?3)
		ON CONFLICT (id) DO UPDATE SET is_group=excluded.is_group, hidden=excluded.hidden`, id, isGroup, hidden)
}

func (s *store) setMember(ctx context.Context, chat, person string, present bool) error {
	if present {
		return s.exec(ctx, `INSERT INTO tl_member (chat, person) VALUES (?1, ?2) ON CONFLICT DO NOTHING`, chat, person)
	}
	return s.exec(ctx, `DELETE FROM tl_member WHERE chat=?1 AND person=?2`, chat, person)
}

func (s *store) members(ctx context.Context, chat string) ([]string, error) {
	rows, err := s.db.QueryContext(ctx, `SELECT person FROM tl_member WHERE chat=?1`, chat)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var people []string
	for rows.Next() {
		var person string
		if err = rows.Scan(&person); err != nil {
			return nil, err
		}
		people = append(people, person)
	}
	return people, rows.Err()
}

func (s *store) deleteChat(ctx context.Context, id string) error {
	for _, query := range []string{
		`DELETE FROM tl_reaction WHERE chat=?1`, `DELETE FROM tl_message WHERE chat=?1`,
		`DELETE FROM tl_member WHERE chat=?1`, `DELETE FROM tl_chat WHERE id=?1`,
	} {
		if err := s.exec(ctx, query, id); err != nil {
			return err
		}
	}
	return nil
}

func (s *store) putMessage(ctx context.Context, id, chat, sender string, sentAt int64, c content) error {
	data, err := json.Marshal(c)
	if err != nil {
		return err
	}
	return s.exec(ctx, `INSERT INTO tl_message (id, chat, sent_at, sender, content) VALUES (?1, ?2, ?3, ?4, ?5)
		ON CONFLICT (id) DO UPDATE SET content=excluded.content`, id, chat, sentAt, sender, string(data))
}

// editMessage replaces the text and keeps the rest of the message.
func (s *store) editMessage(ctx context.Context, id string, edited content) error {
	var raw string
	err := s.db.QueryRowContext(ctx, `SELECT content FROM tl_message WHERE id=?1`, id).Scan(&raw)
	if errors.Is(err, sql.ErrNoRows) {
		return nil
	} else if err != nil {
		return err
	}
	var current content
	if err = json.Unmarshal([]byte(raw), &current); err != nil {
		return err
	}
	current.Text = edited.Text
	if len(edited.Attachments) > 0 {
		current.Attachments = edited.Attachments
	}
	data, err := json.Marshal(current)
	if err != nil {
		return err
	}
	return s.exec(ctx, `UPDATE tl_message SET content=?1 WHERE id=?2`, string(data), id)
}

func (s *store) putReaction(ctx context.Context, id, chat, message, sender, emoji string) error {
	return s.exec(ctx, `INSERT INTO tl_reaction (id, chat, message, sender, emoji) VALUES (?1, ?2, ?3, ?4, ?5)
		ON CONFLICT (id) DO UPDATE SET emoji=excluded.emoji`, id, chat, message, sender, emoji)
}

// remove deletes a message or a reaction. It returns the message to refresh, or removed=true if the message itself is gone.
func (s *store) remove(ctx context.Context, id string) (message string, removed bool, err error) {
	err = s.db.QueryRowContext(ctx, `DELETE FROM tl_reaction WHERE id=?1 RETURNING message`, id).Scan(&message)
	if err == nil || !errors.Is(err, sql.ErrNoRows) {
		return message, false, err
	}
	if err = s.exec(ctx, `DELETE FROM tl_reaction WHERE message=?1`, id); err != nil {
		return "", false, err
	}
	return id, true, s.exec(ctx, `DELETE FROM tl_message WHERE id=?1`, id)
}

// markRead never moves backwards.
func (s *store) markRead(ctx context.Context, chat, message string, fallback int64) error {
	return s.exec(ctx, `UPDATE tl_chat SET last_read=MAX(last_read, COALESCE((SELECT sent_at FROM tl_message WHERE id=?2), ?3)) WHERE id=?1`,
		chat, message, fallback)
}

// markSeen notes that someone else has read up to a message. It returns my newest message that was not seen before,
// or nothing. It never moves backwards.
func (s *store) markSeen(ctx context.Context, chat, message string) (string, error) {
	var newlySeen string
	err := s.db.QueryRowContext(ctx, `SELECT m.id FROM tl_message m JOIN tl_chat c ON c.id=m.chat JOIN tl_message t ON t.id=?2
		WHERE m.chat=?1 AND m.sender=?3 AND m.sent_at>c.seen_until AND m.sent_at<=t.sent_at
		ORDER BY m.sent_at DESC, m.seq DESC LIMIT 1`, chat, message, string(me)).Scan(&newlySeen)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return "", err
	}
	return newlySeen, s.exec(ctx, `UPDATE tl_chat SET seen_until=MAX(seen_until, COALESCE((SELECT sent_at FROM tl_message WHERE id=?2), 0)) WHERE id=?1`,
		chat, message)
}

func (s *store) chats(ctx context.Context, onlyID string, now int64) ([]chatDTO, error) {
	rows, err := s.db.QueryContext(ctx, `
		SELECT c.id, c.name, c.is_group, c.pinned, c.muted_until,
			COALESCE(m.sent_at, 0), COALESCE(m.content, '{}'), COALESCE(m.sender, ''), COALESCE(m.sent_at<=c.seen_until, 0),
			(SELECT COUNT(*) FROM tl_message u WHERE u.chat=c.id AND u.sent_at>c.last_read AND u.sender<>?2),
			(SELECT COUNT(*) FROM tl_member p WHERE p.chat=c.id),
			CASE WHEN c.is_group THEN c.avatar ELSE COALESCE((SELECT o.avatar FROM tl_member d JOIN tl_person o ON o.id=d.person
				WHERE d.chat=c.id AND d.person<>?2 AND o.avatar<>'' LIMIT 1), c.avatar) END
		FROM tl_chat c
		LEFT JOIN tl_message m ON m.seq=(SELECT seq FROM tl_message l WHERE l.chat=c.id ORDER BY l.sent_at DESC, l.seq DESC LIMIT 1)
		WHERE c.hidden=0 AND (?1='' OR c.id=?1)`, onlyID, string(me))
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	chats := []chatDTO{}
	for rows.Next() {
		var c chatDTO
		var mutedUntil int64
		var raw, sender string
		if err = rows.Scan(&c.ID, &c.Title, &c.IsGroup, &c.IsPinned, &mutedUntil, &c.LastActivity, &raw, &sender, &c.PreviewSeen, &c.Unread, &c.Members, &c.avatarURI); err != nil {
			return nil, err
		}
		var last content
		_ = json.Unmarshal([]byte(raw), &last)
		last.Text = tidy(last.Text) // Older versions stored what was left of links.
		c.IsMuted = mutedUntil > now
		c.Preview = preview(last)
		c.PreviewIsMine = sender == string(me)
		c.previewFrom = sender
		c.PreviewSeen = c.PreviewSeen && c.PreviewIsMine
		c.Network, c.NetworkName = s.net.ID, s.net.Name
		chats = append(chats, c)
	}
	if err = rows.Err(); err != nil {
		return nil, err
	}
	_ = rows.Close()
	for i := range chats {
		if from := chats[i].previewFrom; chats[i].IsGroup && from != "" && from != string(me) {
			if name := s.personName(ctx, from); name != unknownPerson {
				chats[i].PreviewSender = name
			}
		}
		if chats[i].Title == "" {
			if chats[i].Title, err = s.titleFromMembers(ctx, chats[i].ID); err != nil {
				return nil, err
			}
		}
	}
	return chats, nil
}

func (s *store) titleFromMembers(ctx context.Context, chat string) (string, error) {
	people, err := s.members(ctx, chat)
	if err != nil {
		return "", err
	}
	var names []string
	for _, person := range people {
		if person != string(me) {
			names = append(names, s.personName(ctx, person))
		}
	}
	sort.Strings(names)
	if len(names) == 0 {
		return unknownPerson, nil
	} else if len(names) > 3 {
		return fmt.Sprintf("%s +%d", strings.Join(names[:3], ", "), len(names)-3), nil
	}
	return strings.Join(names, ", "), nil
}

// mentions finds the members of a chat that are named after an @ in the text.
func (s *store) mentions(ctx context.Context, chat, text string) []string {
	if !strings.Contains(text, "@") {
		return nil
	}
	people, err := s.members(ctx, chat)
	if err != nil {
		return nil // Only the color is missing then.
	}
	var found []string
	for _, person := range people {
		name := s.personName(ctx, person)
		if name == unknownPerson || slices.Contains(found, "@"+name) {
			continue
		}
		for _, rest := range strings.Split(text, "@"+name)[1:] {
			if next, _ := utf8.DecodeRuneInString(rest); !unicode.IsLetter(next) && !unicode.IsDigit(next) {
				found = append(found, "@"+name)
				break
			}
		}
	}
	return found
}

const unknownPerson = "Người dùng"

func (s *store) personName(ctx context.Context, person string) string {
	var name string
	if s.db.QueryRowContext(ctx, `SELECT name FROM tl_person WHERE id=?1`, person).Scan(&name) != nil || name == "" {
		return unknownPerson
	}
	return name
}

func (s *store) hasMessage(ctx context.Context, chat, id string) (bool, error) {
	var found bool
	err := s.db.QueryRowContext(ctx, `SELECT EXISTS (SELECT 1 FROM tl_message WHERE chat=?1 AND id=?2)`, chat, id).Scan(&found)
	return found, err
}

// messages returns the newest messages before the given one, oldest first.
func (s *store) messages(ctx context.Context, chat, before string, limit int) ([]messageDTO, error) {
	return s.query(ctx, `
		SELECT m.id, m.chat, m.sent_at, m.sender, m.content, COALESCE(p.name, ''), COALESCE(m.sent_at<=c.seen_until, 0) FROM tl_message m
		LEFT JOIN tl_chat c ON c.id=m.chat
		LEFT JOIN tl_person p ON p.id=m.sender
		LEFT JOIN tl_message b ON b.id=?2
		WHERE m.chat=?1 AND (?2='' OR m.sent_at<b.sent_at OR (m.sent_at=b.sent_at AND m.seq<b.seq))
		ORDER BY m.sent_at DESC, m.seq DESC LIMIT ?3`, chat, before, limit)
}

func (s *store) message(ctx context.Context, id string) (*messageDTO, error) {
	found, err := s.query(ctx, `
		SELECT m.id, m.chat, m.sent_at, m.sender, m.content, COALESCE(p.name, ''), COALESCE(m.sent_at<=c.seen_until, 0) FROM tl_message m
		LEFT JOIN tl_chat c ON c.id=m.chat
		LEFT JOIN tl_person p ON p.id=m.sender WHERE m.id=?1`, id)
	if err != nil || len(found) == 0 {
		return nil, err
	}
	return &found[0], nil
}

func (s *store) query(ctx context.Context, query string, args ...any) ([]messageDTO, error) {
	rows, err := s.db.QueryContext(ctx, query, args...)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	messages := []messageDTO{}
	for rows.Next() {
		m := messageDTO{Network: s.net.ID}
		var sender, raw string
		if err = rows.Scan(&m.ID, &m.Chat, &m.SentAt, &sender, &raw, &m.Sender, &m.Seen); err != nil {
			return nil, err
		}
		var c content
		if err = json.Unmarshal([]byte(raw), &c); err != nil {
			return nil, err
		}
		c.Text = tidy(c.Text)
		m.IsMine, m.senderID = sender == string(me), sender
		m.Seen = m.Seen && m.IsMine
		for i := range c.Attachments {
			if a := &c.Attachments[i]; a.Kind == "file" && a.Name == "Video" {
				a.Kind = "video" // Stored by an earlier version.
			}
		}
		if m.Sender == "" {
			m.Sender = unknownPerson
		}
		m.Text, m.Attachments, m.ReplyTo = c.Text, c.Attachments, c.ReplyTo
		messages = append(messages, m)
	}
	if err = rows.Err(); err != nil {
		return nil, err
	}
	_ = rows.Close()
	for i, j := 0, len(messages)-1; i < j; i, j = i+1, j-1 {
		messages[i], messages[j] = messages[j], messages[i]
	}
	for i := range messages {
		if messages[i].Reactions, err = s.reactions(ctx, messages[i].ID); err != nil {
			return nil, err
		}
	}
	return messages, nil
}

func (s *store) reactions(ctx context.Context, message string) ([]reactionDTO, error) {
	rows, err := s.db.QueryContext(ctx, `SELECT emoji, COUNT(*), MAX(sender=?2) FROM tl_reaction WHERE message=?1 GROUP BY emoji ORDER BY COUNT(*) DESC, emoji`,
		message, string(me))
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var reactions []reactionDTO
	for rows.Next() {
		var r reactionDTO
		var mine int
		if err = rows.Scan(&r.Emoji, &r.Count, &mine); err != nil {
			return nil, err
		}
		r.IsMine = mine != 0
		reactions = append(reactions, r)
	}
	return reactions, rows.Err()
}

func preview(c content) string {
	if c.Text != "" {
		return strings.Join(strings.Fields(c.Text), " ")
	}
	if len(c.Attachments) == 0 {
		return ""
	}
	switch c.Attachments[0].Kind {
	case "image":
		return "[Hình ảnh]"
	case "voice":
		return "[Tin nhắn thoại]"
	case "video":
		return "[Video]"
	case "shared":
		return "[Liên kết]"
	default:
		return "[Tệp]"
	}
}
