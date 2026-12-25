package main

import (
	"bytes"
	"encoding/json"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func mp3(size int) []byte {
	return append([]byte("ID3\x04\x00\x00\x00\x00\x00\x00"), bytes.Repeat([]byte{7}, size)...)
}

func TestAudioSets(t *testing.T) {
	var all []Entry
	for i, p := range []string{"P/Dracula/CD2/01.mp3", "P/Dracula/CD1/10.mp3", "P/Dracula/CD1/2.mp3", "P/Frankenstein.m4b", "P/Emma.m4b", "P/Q/Jane Eyre 2.m4b", "P/Q/Jane Eyre 1.m4b", "alone.mp3"} {
		all = append(all, Entry{i, p, 10})
	}
	var got []string
	for _, s := range audioSets(all) {
		got = append(got, s.Path+"="+strings.Join(s.names, ","))
	}
	want := "P/Dracula.mp3=CD1 - 2.mp3,CD1 - 10.mp3,CD2 - 01.mp3|P/Frankenstein.m4b=Frankenstein.m4b|P/Emma.m4b=Emma.m4b|P/Q.m4b=Jane Eyre 1.m4b,Jane Eyre 2.m4b|alone.mp3=alone.mp3"
	if strings.Join(got, "|") != want {
		t.Fatal(got)
	}
}

func TestWholeAudiobook(t *testing.T) {
	tor, peer := seed(t, map[string][]byte{"Dracula/01.mp3": mp3(90 << 10), "Dracula/2.mp3": mp3(70 << 10), "Dracula/10.mp3": mp3(50 << 10), "Dracula/cover.jpg": mp3(10), "Dracula/run.exe": []byte("MZ"), "Emma/a.mp3": mp3(2 << 20), "Emma/b.mp3": mp3(2 << 20), "Emma/book.epub": epub(100)})
	_, s := engine(t)
	dir := t.TempDir()
	b, _ := json.Marshal(map[string]any{"id": "book01", "folder": dir, "name": "Bram Stoker - Dracula", "torrent": tor, "peers": []string{peer}, "audio": true})
	if r, err := http.Post(s.URL+"/x/add", "application/json", bytes.NewReader(b)); err != nil || r.StatusCode != 200 {
		t.Fatal(err, r)
	}
	j := until(t, s, "choosing", "error")
	if len(j.Books) != 2 {
		t.Fatalf("%+v", j)
	}
	for _, x := range j.Books {
		if strings.HasSuffix(x.Path, "Dracula.mp3") {
			choose(t, s, x.Index)
		}
	}
	j = until(t, s, "done", "error")
	if j.State != "done" || j.File != filepath.Join(dir, "Bram Stoker - Dracula", "Bram Stoker - Dracula.m3u8") {
		t.Fatalf("%+v", j)
	}
	l, _ := os.ReadFile(j.File)
	if string(l) != "#EXTM3U\r\n01.mp3\r\n2.mp3\r\n10.mp3\r\n" {
		t.Fatalf("%q", l)
	}
	if x, _ := os.ReadFile(filepath.Join(filepath.Dir(j.File), "2.mp3")); !bytes.Equal(x, mp3(70<<10)) {
		t.Fatal("another content")
	}
	in, _ := os.ReadDir(filepath.Dir(j.File))
	if left, _ := os.ReadDir(dir); len(left) != 1 || len(in) != 4 {
		t.Fatal(left, in)
	}
}
