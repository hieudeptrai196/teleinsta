package main

import (
	"context"
	"database/sql"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/rs/zerolog"
	"go.mau.fi/util/dbutil"
	"gopkg.in/yaml.v3"
	"maunium.net/go/mautrix/bridgev2"
	"maunium.net/go/mautrix/bridgev2/bridgeconfig"
	"maunium.net/go/mautrix/bridgev2/commands"
	"maunium.net/go/mautrix/bridgev2/networkid"
	"maunium.net/go/mautrix/bridgev2/status"
	"maunium.net/go/mautrix/id"
)

// service runs one network.
type service struct {
	net    network
	db     *sql.DB
	store  *store
	host   *host
	bridge *bridgev2.Bridge

	filling atomic.Bool
	asked   sync.Map // people whose picture was asked for since the start

	loginLock sync.Mutex
	login     bridgev2.LoginProcess
}

func startService(ctx context.Context, net network, dir, key string, out *output) (*service, error) {
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return nil, err
	}
	db, err := openEncrypted(filepath.Join(dir, net.ID+".db"), key)
	if err != nil {
		return nil, err
	}
	s := &service{net: net, db: db}
	if s.store, err = newStore(ctx, db, net); err != nil {
		_ = db.Close()
		return nil, err
	}
	wrapped, err := dbutil.NewWithDB(db, "sqlite3")
	if err != nil {
		_ = db.Close()
		return nil, err
	}

	connector := net.New()
	example, settings, _ := connector.GetConfig()
	for _, text := range []string{example, net.Settings} {
		if err = yaml.Unmarshal([]byte(text), settings); err != nil {
			_ = db.Close()
			return nil, fmt.Errorf("bad settings: %w", err)
		}
	}

	config := &bridgeconfig.BridgeConfig{
		CommandPrefix:         "!",
		PrivateChatPortalMeta: true,
		BridgeMute:            true,
		// The stored ID of a sent message is then the same as if it had arrived from the network.
		OutgoingMessageReID: true,
		PortalEventBuffer:   64,
		Permissions:         bridgeconfig.PermissionConfig{string(me): &bridgeconfig.PermissionLevelAdmin},
		Backfill: bridgeconfig.BackfillConfig{
			Enabled: true, MaxInitialMessages: 40, MaxCatchupMessages: 200, UnreadHoursThreshold: 720,
			Queue: bridgeconfig.BackfillQueueConfig{Manual: true, BatchSize: 40, MaxBatches: -1},
		},
	}
	s.host = newHost(s.store, out, filepath.Join(dir, "media", net.ID))
	s.host.connected = s.startFilling
	// The library's log can contain names and IDs, so nothing is logged.
	s.bridge = bridgev2.NewBridge(networkid.BridgeID(net.ID), wrapped, zerolog.Nop(), config, s.host, connector, commands.NewProcessor)
	if err = s.bridge.StartConnectors(ctx); err != nil {
		_ = db.Close()
		return nil, err
	}
	if err = s.takeSharedPictures(ctx, filepath.Join(dir, "media")); err != nil {
		_ = db.Close()
		return nil, err
	}
	if err = s.forgetLostPictures(ctx); err != nil {
		_ = db.Close()
		return nil, err
	}
	// Connecting can take a while, and stored chats must be readable meanwhile and without a network.
	go func() {
		if err := s.bridge.StartLogins(s.bridge.BackgroundCtx); err != nil {
			out.event("state", stateDTO{Network: net.ID, State: string(status.StateUnknownError)})
			return
		}
		s.bridge.PostStart(s.bridge.BackgroundCtx)
	}()
	return s, nil
}

func (s *service) stop() {
	s.bridge.StopWithTimeout(5 * time.Second)
	s.host.background.Wait() // Its context is canceled by now.
	_ = s.db.Close()
	// The library does some work on the side that it does not wait for. Close leaves the connections
	// used by that open until it is done, and the storage is only complete after the last one closed.
	for deadline := time.Now().Add(5 * time.Second); s.db.Stats().OpenConnections > 0 && time.Now().Before(deadline); {
		time.Sleep(5 * time.Millisecond)
	}
}

func (s *service) user(ctx context.Context) (*bridgev2.User, error) {
	return s.bridge.GetUserByMXID(ctx, me)
}

func (s *service) signedIn(ctx context.Context) (bool, error) {
	user, err := s.user(ctx)
	if err != nil {
		return false, err
	}
	return len(user.GetUserLogins()) > 0, nil
}

func (s *service) startLogin(ctx context.Context) (*stepDTO, error) {
	s.loginLock.Lock()
	defer s.loginLock.Unlock()
	user, err := s.user(ctx)
	if err != nil {
		return nil, err
	}
	if s.login != nil {
		s.login.Cancel()
	}
	if s.login, err = s.bridge.Network.CreateLogin(ctx, user, s.net.Flow); err != nil {
		return nil, err
	}
	step, err := s.login.Start(ctx)
	if err != nil {
		return nil, err
	}
	return s.toStep(step)
}

// startRestore asks for what is needed to get encrypted history back, without signing in again.
func (s *service) startRestore(ctx context.Context) (*stepDTO, error) {
	s.loginLock.Lock()
	defer s.loginLock.Unlock()
	user, err := s.user(ctx)
	if err != nil {
		return nil, err
	}
	logins := user.GetUserLogins()
	if len(logins) == 0 || s.net.Restore == "" {
		return nil, errors.New("nothing to restore")
	}
	login, err := s.bridge.Network.CreateLogin(ctx, user, s.net.Restore)
	if err != nil {
		return nil, err
	}
	restore, ok := login.(bridgev2.LoginProcessWithOverride)
	if !ok {
		return nil, errors.New("nothing to restore")
	}
	step, err := restore.StartWithOverride(ctx, logins[0])
	if err != nil {
		return nil, err
	}
	if s.login != nil {
		s.login.Cancel()
	}
	s.login = login
	return s.toStep(step)
}

// history says whether encrypted history was restored: available, skipped, restored, or nothing if there is none.
func (s *service) history(ctx context.Context) string {
	user, err := s.user(ctx)
	if err != nil {
		return ""
	}
	for _, login := range user.GetUserLogins() {
		return historyOf(login.FillBridgeState(login.BridgeState.GetPrevUnsent()))
	}
	return ""
}

func historyOf(state status.BridgeState) string {
	history, _ := state.Info["encrypted_history"].(string)
	return history
}

func (s *service) cancelLogin() {
	s.loginLock.Lock()
	defer s.loginLock.Unlock()
	if s.login != nil {
		s.login.Cancel()
		s.login = nil
	}
}

// submitLogin answers the current step. The values are cookies or form fields and are never logged.
func (s *service) submitLogin(ctx context.Context, values map[string]string) (*stepDTO, error) {
	s.loginLock.Lock()
	defer s.loginLock.Unlock()
	if s.login == nil {
		return nil, errors.New("no sign-in in progress")
	}
	step, err := s.submit(ctx, s.login, values)
	if err != nil {
		return nil, err
	}
	return s.toStep(step)
}

func (s *service) submit(ctx context.Context, login bridgev2.LoginProcess, values map[string]string) (*bridgev2.LoginStep, error) {
	if form, ok := login.(bridgev2.LoginProcessUserInput); ok && values[formMarker] != "" {
		fields := make(map[string]string, len(values))
		for name, value := range values {
			if name != formMarker {
				fields[name] = value
			}
		}
		return form.SubmitUserInput(ctx, fields)
	}
	if cookies, ok := login.(bridgev2.LoginProcessCookies); ok {
		return cookies.SubmitCookies(ctx, values)
	}
	return nil, errors.New("this sign-in step is not supported")
}

// formMarker tells form answers apart from cookies.
const formMarker = "_form"

func (s *service) toStep(step *bridgev2.LoginStep) (*stepDTO, error) {
	result := &stepDTO{Step: step.StepID}
	switch step.Type {
	case bridgev2.LoginStepTypeCookies:
		result.Type = "browser"
		result.URL = step.CookiesParams.URL
		result.DoneURL = step.CookiesParams.WaitForURLPattern
		for _, field := range step.CookiesParams.Fields {
			for _, source := range field.Sources {
				if source.Type == bridgev2.LoginCookieTypeCookie {
					result.Cookies = append(result.Cookies, cookieFieldDTO{Name: source.Name, Domain: source.CookieDomain, Required: field.Required})
				}
			}
		}
	case bridgev2.LoginStepTypeUserInput:
		result.Type = "input"
		for _, field := range step.UserInputParams.Fields {
			dto := inputFieldDTO{ID: field.ID, Optional: field.Optional}
			for _, option := range field.Options {
				dto.Options = append(dto.Options, option.Value)
			}
			result.Fields = append(result.Fields, dto)
		}
	case bridgev2.LoginStepTypeComplete:
		result.Type = "done"
		s.login = nil
	default:
		return nil, errors.New("this sign-in step is not supported")
	}
	return result, nil
}

// signOut ends the session and deletes everything stored for the network.
func (s *service) signOut(ctx context.Context) error {
	user, err := s.user(ctx)
	if err != nil {
		return err
	}
	for _, login := range user.GetUserLogins() {
		login.Logout(ctx)
	}
	chats, err := s.store.chats(ctx, "", 0)
	if err != nil {
		return err
	}
	for _, chat := range chats {
		if portal, err := s.bridge.GetPortalByMXID(ctx, id.RoomID(chat.ID)); err == nil && portal != nil {
			_ = portal.Delete(ctx)
		}
		if err = s.host.BotIntent().DeleteRoom(ctx, id.RoomID(chat.ID), false); err != nil {
			return err
		}
	}
	if err = os.RemoveAll(s.host.mediaDir); err != nil {
		return err
	}
	s.asked.Clear()
	return s.forgetLostPictures(ctx)
}

// messages reads stored messages, and asks the network for older ones when the stored ones run out.
func (s *service) messages(ctx context.Context, chat, before string, limit int) ([]messageDTO, error) {
	if limit < 1 || limit > 200 {
		return nil, errors.New("bad limit")
	}
	if before != "" {
		if known, err := s.store.hasMessage(ctx, chat, before); err != nil {
			return nil, err
		} else if !known {
			return []messageDTO{}, nil
		}
	}
	found, err := s.store.messages(ctx, chat, before, limit)
	if err != nil {
		return nil, err
	}
	// A chat with something to show opens at once; older messages are fetched when scrolling up.
	if len(found) < limit && (before != "" || len(found) == 0) {
		s.host.shown.Delete(chat) // The answer will contain them.
		_ = s.fetchOlder(ctx, chat)
		// From here on whatever arrives is reported, so nothing is missed between this and reading again.
		s.host.shown.Store(chat, true)
		if found, err = s.store.messages(ctx, chat, before, limit); err != nil {
			return nil, err
		}
	} else {
		s.host.shown.Store(chat, true)
		if len(found) < limit {
			s.host.background.Go(func() { _ = s.fetchOlder(s.bridge.BackgroundCtx, chat) })
		}
	}
	for i := range found {
		s.host.present(ctx, &found[i])
	}
	if before == "" {
		s.host.background.Go(func() { s.fillOpenChat(s.bridge.BackgroundCtx, chat) })
	}
	return found, nil
}

// olderWait is how long a chat waits for older messages before it opens without them.
var olderWait = 15 * time.Second

func (s *service) fetchOlder(ctx context.Context, chat string) error {
	portal, err := s.bridge.GetPortalByMXID(ctx, id.RoomID(chat))
	if err != nil || portal == nil {
		return errors.New("unknown chat")
	}
	logins, err := s.bridge.GetUserLoginsInPortal(ctx, portal.PortalKey)
	if err != nil || len(logins) == 0 || !logins[0].Client.IsLoggedIn() {
		return errors.New("not connected")
	}
	// Without this check the request below would wait forever once the start of the chat was reached.
	if task, err := s.bridge.DB.BackfillTask.GetNextForPortal(ctx, portal.PortalKey, false); err != nil || task == nil {
		return errors.New("nothing older")
	}
	// The request goes on after the chat has opened; what it finds is then reported as it arrives.
	request, cancel := context.WithTimeout(s.bridge.BackgroundCtx, 2*time.Minute)
	done := make(chan error, 1)
	go s.bridge.WakeupBackfillQueue(&bridgev2.ManualBackfill{
		Source: logins[0], Portal: portal, RequestCtx: request, DoneCallback: func(err error) {
			cancel()
			select {
			case done <- err:
			default:
			}
		},
	})
	select {
	case err = <-done:
		return err
	case <-time.After(olderWait):
		return errors.New("still loading")
	case <-ctx.Done():
		return ctx.Err()
	}
}

// publicError keeps account details and addresses out of what the app shows.
func publicError(err error) string {
	var resp bridgev2.RespError
	if errors.As(err, &resp) && resp.ErrCode != "" {
		return resp.ErrCode
	}
	text := err.Error()
	if strings.ContainsAny(text, "/@") || len(text) > 120 {
		return "failed"
	}
	return text
}
