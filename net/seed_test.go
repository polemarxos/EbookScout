package main

import (
	"os"
	"path/filepath"
	"testing"
	"time"
)

// TestSeedForApp offers an example torrent to the tests of the Windows app. It ends when the file "stop" appears.
func TestSeedForApp(t *testing.T) {
	dir := os.Getenv("EBOOKSCOUT_SEED")
	if dir == "" {
		t.Skip("only for the tests of the app")
	}
	tor, peer := seed(t, map[string][]byte{"Bram Stoker/Dracula.epub": epub(200 << 10), "Bram Stoker/Dracula's Guest.epub": epub(100 << 10), "Mary Shelley/Frankenstein.epub": epub(100 << 10), "setup.exe": []byte("MZ")})
	os.WriteFile(filepath.Join(dir, "pack.torrent"), tor, 0o644)
	os.WriteFile(filepath.Join(dir, "peer.tmp"), []byte(peer), 0o644)
	os.Rename(filepath.Join(dir, "peer.tmp"), filepath.Join(dir, "peer"))
	for i := 0; i < 900; i++ {
		if _, err := os.Stat(filepath.Join(dir, "stop")); err == nil {
			return
		}
		time.Sleep(200 * time.Millisecond)
	}
}
