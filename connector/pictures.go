package main

import (
	"context"
	"image"
	"image/color"
	_ "image/jpeg"
	"image/png"
	"os"
	"path/filepath"
	"slices"
	"strings"
	"time"

	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/database"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/bridgev2/status"
	"maunium.net/go/mautrix/id"
)

// The network sends most pictures by itself right after connecting. The rest are asked for slowly,
// because a burst of requests is not what a person would cause.
var (
	picturesAfter = []time.Duration{5 * time.Second, time.Minute}
	pictureEvery  = 700 * time.Millisecond
)

const (
	combinedPrefix = "combined:"
	combinedSize   = 192
	maxFaces       = 4
)

// startFilling finds the missing pictures of everything in the chat list.
func (s *service) startFilling() {
	if !s.filling.CompareAndSwap(false, true) {
		return
	}
	s.host.background.Go(func() {
		defer s.filling.Store(false)
		ctx := s.bridge.BackgroundCtx
		for _, wait := range picturesAfter {
			if !pause(ctx, wait) {
				return
			}
			s.fillMine(ctx)
			chats, err := s.store.chats(ctx, "", time.Now().UnixMilli())
			if err != nil {
				return
			}
			slices.SortFunc(chats, func(a, b chatDTO) int { return int(min(1, max(-1, b.LastActivity-a.LastActivity))) })
			for i, chat := range chats {
				if i < 3 && s.store.avatarOf(ctx, s.host.myself(ctx)) == "" {
					s.askChat(ctx, chat.ID) // Describes the user too.
				}
				s.fillChat(ctx, chat)
			}
		}
	})
}

// takeSharedPictures moves this network's files out of the folder that all networks used to share,
// where signing out of one deleted the pictures of the others.
func (s *service) takeSharedPictures(ctx context.Context, shared string) error {
	files, err := sharedPictures(shared)
	if err != nil || len(files) == 0 {
		return err
	}
	uris, err := s.store.media(ctx)
	if err != nil {
		return err
	}
	for _, uri := range uris {
		target := s.host.mediaPath(uri)
		// A lost picture is asked for again, so one that can not be moved is no reason to stop.
		if _, err = os.Stat(target); os.IsNotExist(err) {
			_ = os.Rename(filepath.Join(shared, filepath.Base(target)), target)
		}
	}
	return nil
}

// removeSharedPictures deletes what no network took.
func removeSharedPictures(shared string) error {
	files, err := sharedPictures(shared)
	if err != nil {
		return err
	}
	for _, file := range files {
		_ = os.Remove(file) // Tried again at the next start.
	}
	return nil
}

// sharedPictures lists the files directly in the folder; the networks have folders of their own inside it.
func sharedPictures(shared string) ([]string, error) {
	entries, err := os.ReadDir(shared)
	if os.IsNotExist(err) {
		return nil, nil
	} else if err != nil {
		return nil, err
	}
	var files []string
	for _, entry := range entries {
		if entry.Type().IsRegular() {
			files = append(files, filepath.Join(shared, entry.Name()))
		}
	}
	return files, nil
}

// forgetLostPictures makes pictures of people and groups count as missing when their file is gone, as after signing out.
// The network's address of a picture is not kept, so it has to be asked for again.
func (s *service) forgetLostPictures(ctx context.Context) error {
	pictures, err := s.store.avatars(ctx)
	if err != nil {
		return err
	}
	for person, uri := range pictures {
		if _, err = os.Stat(s.host.mediaPath(uri)); !os.IsNotExist(err) {
			continue
		}
		if ghostID, ok := s.host.ParseGhostMXID(id.UserID(person)); ok {
			ghost, err := s.bridge.GetExistingGhostByID(ctx, ghostID)
			if err != nil {
				return err
			}
			if ghost != nil {
				ghost.AvatarID, ghost.AvatarMXC, ghost.AvatarHash, ghost.AvatarSet = "", "", [32]byte{}, false
				if err = s.bridge.DB.Ghost.Update(ctx, ghost.Ghost); err != nil {
					return err
				}
			}
		}
		if err = s.store.exec(ctx, `UPDATE tl_person SET avatar='' WHERE id=?1`, person); err != nil {
			return err
		}
	}
	groups, err := s.store.groupPictures(ctx)
	if err != nil {
		return err
	}
	for chat, uri := range groups {
		if _, err = os.Stat(s.host.mediaPath(uri)); !os.IsNotExist(err) {
			continue
		}
		portal, err := s.bridge.GetPortalByMXID(ctx, id.RoomID(chat))
		if err != nil {
			return err
		}
		if portal != nil {
			portal.AvatarID, portal.AvatarMXC, portal.AvatarHash, portal.AvatarSet = "", "", [32]byte{}, false
			if err = portal.Save(ctx); err != nil {
				return err
			}
		}
		if err = s.store.exec(ctx, `UPDATE tl_chat SET avatar='' WHERE id=?1`, chat); err != nil {
			return err
		}
	}
	return nil
}

// fillMine asks for the user's own picture.
func (s *service) fillMine(ctx context.Context) {
	user, err := s.user(ctx)
	if err != nil {
		return
	}
	if logins := user.GetUserLogins(); len(logins) > 0 {
		s.askNetwork(ctx, logins[0], networkid.UserID(logins[0].ID))
	}
}

func (s *service) fillChat(ctx context.Context, chat chatDTO) {
	missing := chat.avatarURI == ""
	if strings.HasPrefix(chat.avatarURI, combinedPrefix) {
		_, err := os.Stat(s.host.mediaPath(chat.avatarURI))
		missing = err != nil
	}
	if !missing {
		return
	}
	if chat.IsGroup && chat.avatarURI == "" {
		s.askChat(ctx, chat.ID)
		if now, err := s.store.chats(ctx, chat.ID, time.Now().UnixMilli()); err == nil && len(now) == 1 && now[0].avatarURI != "" {
			return
		}
	}
	people, err := s.store.members(ctx, chat.ID)
	if err != nil {
		return
	}
	var faces []string
	for i, person := range people {
		if len(faces) == maxFaces || i == 2*maxFaces {
			break
		}
		s.askPicture(ctx, chat.ID, person)
		if person != string(me) && s.store.avatarOf(ctx, person) == "" {
			s.askChat(ctx, chat.ID)
		}
		if uri := s.store.avatarOf(ctx, person); uri != "" && person != string(me) {
			faces = append(faces, uri)
		}
	}
	if chat.IsGroup {
		s.combine(ctx, chat.ID, faces)
	}
}

// fillOpenChat finds the pictures of the people writing in a chat that is being looked at.
func (s *service) fillOpenChat(ctx context.Context, chat string) {
	people, err := s.store.members(ctx, chat)
	if err != nil {
		return
	}
	found := false
	for i, person := range people {
		if i == 20 {
			break // Large groups fill up as people write.
		}
		if person == string(me) || s.store.avatarOf(ctx, person) != "" {
			continue
		}
		if !s.askPicture(ctx, chat, person) {
			s.askChat(ctx, chat)
		}
		found = s.store.avatarOf(ctx, person) != "" || found
	}
	if !found {
		return
	}
	// The messages were already handed out without these pictures.
	if shown, err := s.store.messages(ctx, chat, "", 40); err == nil {
		for i := range shown {
			s.host.present(ctx, &shown[i])
			s.host.out.event("message", &shown[i])
		}
	}
}

// askChat asks the network to describe a chat, at most once per start. Some networks say nothing about
// a single person, so this is the only way to get the pictures of the people in it, the user included.
func (s *service) askChat(ctx context.Context, chat string) {
	portal, err := s.bridge.GetPortalByMXID(ctx, id.RoomID(chat))
	if err != nil || portal == nil {
		return
	}
	logins, err := s.bridge.GetUserLoginsInPortal(ctx, portal.PortalKey)
	if err != nil || len(logins) == 0 || logins[0].BridgeState.GetPrevUnsent().StateEvent != status.StateConnected {
		return
	}
	if _, before := s.asked.LoadOrStore(chat, true); before {
		return
	}
	info, err := logins[0].Client.GetChatInfo(ctx, portal)
	if err != nil {
		s.asked.Delete(chat) // The second round tries again.
	} else if info != nil {
		if info.Avatar != nil && portal.AvatarMXC == "" {
			portal.UpdateInfo(ctx, &bridgev2.ChatInfo{Avatar: info.Avatar}, logins[0], nil, time.Time{})
		}
		if info.Members != nil {
			for _, member := range info.Members.Members {
				s.takePicture(ctx, member)
			}
			for _, member := range info.Members.MemberMap {
				s.takePicture(ctx, member)
			}
		}
	}
	pause(ctx, pictureEvery)
}

func (s *service) takePicture(ctx context.Context, member bridgev2.ChatMember) {
	if member.UserInfo == nil || member.UserInfo.Avatar == nil || member.Sender == "" ||
		s.store.avatarOf(ctx, string(s.host.FormatGhostMXID(member.Sender))) != "" {
		return
	}
	if ghost, err := s.bridge.GetGhostByID(ctx, member.Sender); err == nil && ghost != nil {
		// The library skips a picture it believes it has, but it is not here.
		ghost.AvatarID, ghost.AvatarMXC, ghost.AvatarHash, ghost.AvatarSet = "", "", [32]byte{}, false
		ghost.UpdateInfo(ctx, &bridgev2.UserInfo{Avatar: member.UserInfo.Avatar})
	}
}

// askPicture asks the network for someone's picture if there is none, at most once per start.
func (s *service) askPicture(ctx context.Context, chat, person string) (found bool) {
	ghostID, ok := s.host.ParseGhostMXID(id.UserID(person))
	if !ok || s.store.avatarOf(ctx, person) != "" {
		return false
	}
	portal, err := s.bridge.GetPortalByMXID(ctx, id.RoomID(chat))
	if err != nil || portal == nil {
		return false
	}
	logins, err := s.bridge.GetUserLoginsInPortal(ctx, portal.PortalKey)
	if err != nil || len(logins) == 0 {
		return false
	}
	return s.askNetwork(ctx, logins[0], ghostID)
}

func (s *service) askNetwork(ctx context.Context, login *bridgev2.UserLogin, ghostID networkid.UserID) (found bool) {
	person := string(s.host.FormatGhostMXID(ghostID))
	if s.store.avatarOf(ctx, person) != "" || login.BridgeState.GetPrevUnsent().StateEvent != status.StateConnected {
		return false
	}
	if _, before := s.asked.LoadOrStore(person, true); before {
		return false
	}
	ghost, err := s.bridge.GetGhostByID(ctx, ghostID)
	if err != nil || ghost == nil {
		return false
	}
	// The networks only answer for people who have no name yet, so ask as if this one had none.
	stranger := &bridgev2.Ghost{Ghost: &database.Ghost{BridgeID: ghost.BridgeID, ID: ghost.ID}, Bridge: s.bridge}
	info, err := login.Client.GetUserInfo(ctx, stranger)
	if err == nil && info != nil {
		if ghost.Name != "" {
			info.Name = nil
		}
		ghost.UpdateInfo(ctx, info)
	}
	if err != nil || info != nil { // Otherwise nothing was asked.
		pause(ctx, pictureEvery)
	}
	return s.store.avatarOf(ctx, person) != ""
}

// combine makes a picture for a group that has none out of the faces of its members.
func (s *service) combine(ctx context.Context, chat string, uris []string) {
	var faces []image.Image
	for _, uri := range uris {
		if face := readPicture(s.host.mediaPath(uri)); face != nil {
			faces = append(faces, face)
		}
	}
	if len(faces) < 2 {
		return // One face would look like a chat with that person.
	}
	uri := combinedPrefix + hash(append([]string{chat}, uris...)...)
	err := s.host.saveMedia(uri, func(file *os.File) error { return png.Encode(file, combineFaces(faces)) })
	if err != nil {
		return
	}
	// The group may have got its own picture meanwhile.
	if s.store.exec(ctx, `UPDATE tl_chat SET avatar=?1 WHERE id=?2 AND (avatar='' OR avatar LIKE 'combined:%')`, uri, chat) == nil {
		s.host.chatChangedID(ctx, chat)
	}
}

func readPicture(path string) image.Image {
	file, err := os.Open(path)
	if err != nil {
		return nil
	}
	defer file.Close()
	if config, _, err := image.DecodeConfig(file); err != nil || config.Width > 4096 || config.Height > 4096 {
		return nil
	}
	if _, err = file.Seek(0, 0); err != nil {
		return nil
	}
	picture, _, err := image.Decode(file)
	if err != nil {
		return nil
	}
	return picture
}

// combineFaces puts two faces side by side, three as one large and two small, and four in a square.
func combineFaces(faces []image.Image) image.Image {
	const all, half, gap = combinedSize, combinedSize / 2, 2
	cells := []image.Rectangle{image.Rect(0, 0, half-gap, all), image.Rect(half+gap, 0, all, all)}
	if len(faces) >= 3 {
		cells = []image.Rectangle{cells[0], image.Rect(half+gap, 0, all, half-gap), image.Rect(half+gap, half+gap, all, all)}
	}
	if len(faces) >= 4 {
		cells = append(cells[1:], image.Rect(0, 0, half-gap, half-gap), image.Rect(0, half+gap, half-gap, all))
	}
	result := image.NewRGBA(image.Rect(0, 0, all, all))
	for i := range result.Pix {
		result.Pix[i] = 255
	}
	for i, cell := range cells {
		drawCropped(result, cell, faces[i])
	}
	return result
}

// drawCropped fills the cell with the middle of the picture, averaging the pixels that end up in the same place.
func drawCropped(target *image.RGBA, cell image.Rectangle, picture image.Image) {
	from := picture.Bounds()
	scale := min(float64(from.Dx())/float64(cell.Dx()), float64(from.Dy())/float64(cell.Dy()))
	left := float64(from.Min.X) + (float64(from.Dx())-scale*float64(cell.Dx()))/2
	top := float64(from.Min.Y) + (float64(from.Dy())-scale*float64(cell.Dy()))/2
	for y := range cell.Dy() {
		y0 := int(top + float64(y)*scale)
		y1 := min(from.Max.Y, max(y0+1, int(top+float64(y+1)*scale)))
		for x := range cell.Dx() {
			x0 := int(left + float64(x)*scale)
			x1 := min(from.Max.X, max(x0+1, int(left+float64(x+1)*scale)))
			var r, g, b, n uint32
			for py := y0; py < y1; py++ {
				for px := x0; px < x1; px++ {
					pr, pg, pb, _ := picture.At(px, py).RGBA()
					r, g, b, n = r+pr>>8, g+pg>>8, b+pb>>8, n+1
				}
			}
			if n > 0 {
				target.SetRGBA(cell.Min.X+x, cell.Min.Y+y, color.RGBA{uint8(r / n), uint8(g / n), uint8(b / n), 255})
			}
		}
	}
}

func pause(ctx context.Context, d time.Duration) bool {
	select {
	case <-ctx.Done():
		return false
	case <-time.After(d):
		return ctx.Err() == nil
	}
}
