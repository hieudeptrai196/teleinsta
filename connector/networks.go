package main

import (
	"go.mau.fi/mautrix-meta/pkg/connector"
	"go.mau.fi/mautrix-meta/pkg/igconnector"
	"maunium.net/go/mautrix/bridgev2"
)

// network describes one messaging service. To add a service, add an entry here:
// nothing else in this program or in the app depends on which services exist.
type network struct {
	ID   string
	Name string
	// Flow is the sign-in method that takes the cookies of a normal web sign-in.
	Flow string
	// Restore is the way to get encrypted history back later, if the network has one.
	Restore string
	// Settings overrides the library's default configuration (YAML).
	Settings string
	New      func() bridgev2.NetworkConnector
}

var networks = []network{
	{
		ID:   "messenger",
		Name: "Messenger",
		Flow: connector.FlowIDFacebookCookies,
		// The user can skip this while signing in and do it later.
		Restore: connector.FlowIDMessengerHistory,
		// e2ee_backfill offers to restore encrypted history with the user's PIN.
		Settings: "e2ee_backfill: true\nmarketplace_space: false\ncache_connection_state: true\nthread_backfill: {batch_count: 1}\n",
		New:      func() bridgev2.NetworkConnector { return &connector.MetaConnector{} },
	},
	{
		ID:       "instagram",
		Name:     "Instagram",
		Flow:     igconnector.FlowIDCookies,
		Settings: "disable_typing: true\n",
		New:      func() bridgev2.NetworkConnector { return &igconnector.IGConnector{} },
	},
}
