// Command teleinsta-link sends and receives messages for the Teleinsta app. See README.md.
package main

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"io"
	"os"
	"path/filepath"
	"strings"
	"time"
)

type server struct {
	out      *output
	services map[string]*service
	order    []string
}

func main() {
	if err := run(context.Background(), os.Stdin, os.Stdout, networks); err != nil {
		os.Exit(1)
	}
}

// run serves requests until the input closes, which happens when the app exits for any reason.
func run(ctx context.Context, in io.Reader, w io.Writer, nets []network) error {
	out := newOutput(w)
	lines := bufio.NewReaderSize(in, 1<<16)
	first, err := readRequest(lines)
	if err != nil {
		return err
	}
	if first.Op != "init" {
		out.write(response{ID: first.ID, Error: "init must come first"})
		return errors.New("not initialized")
	}
	s := &server{out: out, services: map[string]*service{}}
	defer func() {
		for _, svc := range s.services {
			svc.stop()
		}
	}()
	for _, net := range nets {
		svc, err := startService(ctx, net, first.Dir, first.Key, out)
		if err != nil {
			out.write(response{ID: first.ID, Error: publicError(err)})
			return err
		}
		s.services[net.ID] = svc
		s.order = append(s.order, net.ID)
	}
	if err = removeSharedPictures(filepath.Join(first.Dir, "media")); err != nil {
		out.write(response{ID: first.ID, Error: publicError(err)})
		return err
	}
	out.write(response{ID: first.ID, Result: true})

	for {
		req, err := readRequest(lines)
		if errors.Is(err, io.EOF) {
			return nil
		} else if err != nil {
			return err
		}
		go func() {
			limit := 3 * time.Minute
			if req.Op == "send" || req.Op == "media" {
				limit = 15 * time.Minute // Large files.
			}
			ctx, cancel := context.WithTimeout(ctx, limit)
			defer cancel()
			result, err := s.handle(ctx, req)
			if err != nil {
				out.write(response{ID: req.ID, Error: publicError(err)})
				return
			}
			out.write(response{ID: req.ID, Result: result})
		}()
	}
}

func readRequest(lines *bufio.Reader) (*request, error) {
	line, err := lines.ReadBytes('\n')
	if err != nil {
		return nil, err
	}
	var req request
	return &req, json.Unmarshal(line, &req)
}

type networkDTO struct {
	ID       string `json:"id"`
	Name     string `json:"name"`
	SignedIn bool   `json:"signedIn"`
	Avatar   string `json:"avatar,omitempty"`  // my own picture, a local path
	History  string `json:"history,omitempty"` // of encrypted chats: available, skipped or restored
}

func (s *server) handle(ctx context.Context, req *request) (any, error) {
	switch req.Op {
	case "networks":
		result := []networkDTO{}
		for _, id := range s.order {
			signedIn, err := s.services[id].signedIn(ctx)
			if err != nil {
				return nil, err
			}
			result = append(result, networkDTO{ID: id, Name: s.services[id].net.Name, SignedIn: signedIn, Avatar: s.services[id].host.myPicture(ctx), History: s.services[id].history(ctx)})
		}
		return result, nil
	case "chats":
		result := []chatDTO{}
		for _, id := range s.order {
			chats, err := s.services[id].store.chats(ctx, "", time.Now().UnixMilli())
			if err != nil {
				return nil, err
			}
			for i := range chats {
				s.services[id].host.presentChat(&chats[i])
			}
			result = append(result, chats...)
		}
		return result, nil
	}

	svc := s.services[req.Network]
	if svc == nil {
		return nil, errors.New("unknown network")
	}
	switch req.Op {
	case "messages":
		return svc.messages(ctx, req.Chat, req.Before, req.Limit)
	case "send":
		return svc.send(ctx, req.Chat, req.Text, req.ReplyTo, req.Path)
	case "react":
		return true, svc.react(ctx, req.Chat, req.Message, req.Emoji)
	case "media":
		return svc.media(ctx, req.URI)
	case "read":
		// Local only: the other side is not told.
		if err := svc.store.markRead(ctx, req.Chat, "", time.Now().UnixMilli()); err != nil {
			return nil, err
		}
		svc.host.chatChangedID(ctx, req.Chat)
		return true, nil
	case "login":
		return svc.startLogin(ctx)
	case "restore":
		return svc.startRestore(ctx)
	case "submit":
		return svc.submitLogin(ctx, req.Values)
	case "cancel":
		svc.cancelLogin()
		return true, nil
	case "logout":
		return true, svc.signOut(ctx)
	}
	return nil, errors.New("unknown request " + strings.TrimSpace(req.Op))
}
