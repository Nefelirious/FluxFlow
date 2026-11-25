package main

import (
	"encoding/json"
	"os"
	"path/filepath"
)

// Settings are saved in ~/Library/Application Support/FluxFlow/mac-settings.json.
type Settings struct {
	LeadMs     int    `json:"leadMs"`     // aim this far ahead of the fish (the time a key press needs to reach the game)
	ReelKey    string `json:"reelKey"`    // "E" or "B"
	CastKey    string `json:"castKey"`    // "E" or "B"
	AutoCast   bool   `json:"autoCast"`   // also cast when the "Cast" prompt shows
	AfkMinutes int    `json:"afkMinutes"` // Anti-AFK presses at least this often
	AfkSwitch  bool   `json:"afkSwitch"`  // Anti-AFK may bring Roblox to the front for a moment
}

func defaultSettings() Settings {
	return Settings{LeadMs: 40, ReelKey: "E", CastKey: "E", AfkMinutes: 5, AfkSwitch: true}
}

func settingsPath() string {
	dir, err := os.UserConfigDir()
	if err != nil {
		return ""
	}
	return filepath.Join(dir, "FluxFlow", "mac-settings.json")
}

func loadSettings() Settings {
	s := defaultSettings()
	if p := settingsPath(); p != "" {
		if b, err := os.ReadFile(p); err == nil {
			_ = json.Unmarshal(b, &s)
		}
	}
	s.fix()
	return s
}

func (s *Settings) fix() {
	s.LeadMs = max(0, min(250, s.LeadMs))
	s.AfkMinutes = max(1, min(15, s.AfkMinutes))
	if s.ReelKey != "B" {
		s.ReelKey = "E"
	}
	if s.CastKey != "B" {
		s.CastKey = "E"
	}
}

func (s Settings) save() {
	p := settingsPath()
	if p == "" {
		return
	}
	_ = os.MkdirAll(filepath.Dir(p), 0o755)
	b, _ := json.MarshalIndent(s, "", "  ")
	_ = os.WriteFile(p, b, 0o644)
}
