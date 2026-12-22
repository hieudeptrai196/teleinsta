package main

import (
	"context"
	"image"
	"image/color"
	_ "image/jpeg"
	"image/png"
	"os"
	"slices"
	"strings"
	"time"

	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/database"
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
			chats, err := s.store.chats(ctx, "", time.Now().UnixMilli())
			if err != nil {
				return
			}
			slices.SortFunc(chats, func(a, b chatDTO) int { return int(min(1, max(-1, b.LastActivity-a.LastActivity))) })
			for _, chat := range chats {
				s.fillChat(ctx, chat)
			}
		}
	})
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
		found = s.askPicture(ctx, chat, person) || found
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
	if err != nil || len(logins) == 0 || logins[0].BridgeState.GetPrevUnsent().StateEvent != status.StateConnected {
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
	info, err := logins[0].Client.GetUserInfo(ctx, stranger)
	if err == nil && info != nil {
		if ghost.Name != "" {
			info.Name = nil
		}
		ghost.UpdateInfo(ctx, info)
	}
	pause(ctx, pictureEvery)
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
