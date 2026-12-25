package main

import (
	"archive/zip"
	"bytes"
	"crypto/rand"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/bencode"
	"github.com/anacrolix/torrent/metainfo"
)

func epub(size int) []byte {
	var b bytes.Buffer
	z := zip.NewWriter(&b)
	w, _ := z.CreateHeader(&zip.FileHeader{Name: "mimetype", Method: zip.Store})
	w.Write([]byte("application/epub+zip"))
	w, _ = z.Create("META-INF/container.xml")
	w.Write([]byte("<container/>"))
	w, _ = z.CreateHeader(&zip.FileHeader{Name: "OEBPS/a.xhtml", Method: zip.Store})
	x := make([]byte, size)
	rand.Read(x)
	w.Write(x)
	z.Close()
	return b.Bytes()
}

// seed offers a torrent of these files on this computer. It returns the torrent file and the address.
func seed(t *testing.T, files map[string][]byte) ([]byte, string) {
	src := t.TempDir()
	root := filepath.Join(src, "Example Pack")
	for n, b := range files {
		p := filepath.Join(root, filepath.FromSlash(n))
		os.MkdirAll(filepath.Dir(p), 0o755)
		if err := os.WriteFile(p, b, 0o644); err != nil {
			t.Fatal(err)
		}
	}
	info := metainfo.Info{PieceLength: 32 << 10}
	if err := info.BuildFromFilePath(root); err != nil {
		t.Fatal(err)
	}
	mi := metainfo.MetaInfo{InfoBytes: bencode.MustMarshal(info)}
	var tor bytes.Buffer
	mi.Write(&tor)
	c := torrent.TestingConfig(t)
	c.DataDir, c.Seed, c.NoUpload = src, true, false
	c.MaxAllocPeerRequestDataPerConn = 1 << 20
	cl, err := torrent.NewClient(c)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { cl.Close() })
	st, _ := cl.AddTorrent(&mi)
	st.VerifyData()
	return tor.Bytes(), fmt.Sprintf("127.0.0.1:%d", cl.LocalPort())
}

func engine(t *testing.T) (*App, *httptest.Server) {
	n, code, err := NewNetwork(Config{Mode: "direct"})
	if err != nil {
		t.Fatal(code, err)
	}
	a := &App{net: n, jobs: map[string]*Job{}}
	a.cfg.Token = "x"
	s := httptest.NewServer(a.routes())
	t.Cleanup(func() { a.stopJobs(); s.Close(); n.Close() })
	return a, s
}

type jobNow struct {
	ID, State, Error, File string
	Size                   int64
	Books                  []Entry
}

func until(t *testing.T, s *httptest.Server, states ...string) jobNow {
	t.Helper()
	var last jobNow
	for i := 0; i < 300; i++ {
		r, err := http.Get(s.URL + "/x/jobs")
		if err != nil {
			t.Fatal(err)
		}
		var l struct{ Jobs []jobNow }
		json.NewDecoder(r.Body).Decode(&l)
		r.Body.Close()
		if len(l.Jobs) == 1 {
			last = l.Jobs[0]
			for _, x := range states {
				if last.State == x {
					return last
				}
			}
		}
		time.Sleep(100 * time.Millisecond)
	}
	t.Fatalf("still %+v", last)
	return last
}

func add(t *testing.T, s *httptest.Server, dir string, tor []byte, peer string) {
	t.Helper()
	b, _ := json.Marshal(map[string]any{"id": "book01", "folder": dir, "name": "Example Author - Second", "torrent": tor, "peers": []string{peer}})
	r, err := http.Post(s.URL+"/x/add", "application/json", bytes.NewReader(b))
	if err != nil || r.StatusCode != 200 {
		t.Fatal(err, r)
	}
}

func choose(t *testing.T, s *httptest.Server, n int) int {
	r, err := http.Post(fmt.Sprintf("%s/x/choose?id=book01&index=%d", s.URL, n), "", nil)
	if err != nil {
		t.Fatal(err)
	}
	return r.StatusCode
}

func TestOnlyTheChosenBook(t *testing.T) {
	want := epub(300 << 10)
	tor, peer := seed(t, map[string][]byte{"a/First.epub": epub(2 << 20), "b/Second.epub": want, "c/Third.epub": epub(2 << 20), "setup.exe": bytes.Repeat([]byte("MZ"), 90000), "Second.epub.lnk": []byte("L")})
	_, s := engine(t)
	dir := t.TempDir()
	add(t, s, dir, tor, peer)
	j := until(t, s, "choosing", "error")
	if len(j.Books) != 3 {
		t.Fatalf("%+v", j)
	}
	at := -1
	for _, b := range j.Books {
		if strings.HasSuffix(b.Path, "Second.epub") {
			at = b.Index
		}
	}
	if choose(t, s, 99) != 400 {
		t.Fatal("a file that is not in the list was accepted")
	}
	if choose(t, s, at) != 200 {
		t.Fatal("not accepted")
	}
	j = until(t, s, "done", "error")
	if j.State != "done" || filepath.Base(j.File) != "Example Author - Second.epub" {
		t.Fatalf("%+v", j)
	}
	got, _ := os.ReadFile(j.File)
	if !bytes.Equal(got, want) {
		t.Fatal("another content")
	}
	left, _ := os.ReadDir(dir)
	if len(left) != 1 {
		t.Fatal(left)
	}
}

func TestAFalseBookIsRefused(t *testing.T) {
	tor, peer := seed(t, map[string][]byte{"Second.epub": append([]byte("MZ\x90\x00"), make([]byte, 90000)...), "note.txt": []byte("hello")})
	_, s := engine(t)
	dir := t.TempDir()
	add(t, s, dir, tor, peer)
	j := until(t, s, "choosing", "error")
	for _, b := range j.Books {
		if strings.HasSuffix(b.Path, ".epub") {
			choose(t, s, b.Index)
		}
	}
	if j = until(t, s, "done", "error"); j.Error != "notbook" {
		t.Fatalf("%+v", j)
	}
	if left, _ := os.ReadDir(dir); len(left) != 0 {
		t.Fatal(left)
	}
}

func TestNoBook(t *testing.T) {
	tor, peer := seed(t, map[string][]byte{"a.exe": []byte("MZ"), "b.scr": []byte("x")})
	_, s := engine(t)
	add(t, s, t.TempDir(), tor, peer)
	if j := until(t, s, "choosing", "error"); j.Error != "nobook" {
		t.Fatalf("%+v", j)
	}
}

func TestLooksRight(t *testing.T) {
	d := t.TempDir()
	mobi := append(make([]byte, 60), []byte("BOOKMOBI and more bytes")...)
	greek := []byte(strings.Repeat("Καλημέρα κόσμε. ", 400))
	for i, x := range []struct {
		ext  string
		b    []byte
		good bool
	}{{".epub", epub(10), true}, {".epub", []byte("PK\x03\x04 broken"), false}, {".cbz", epub(10), false}, {".pdf", []byte("%PDF-1.7\n"), true}, {".pdf", []byte("MZ"), false},
		{".mobi", mobi, true}, {".azw3", mobi, true}, {".mobi", []byte("short"), false}, {".txt", greek, true}, {".txt", append([]byte("MZ"), 0, 0, 1), false},
		{".txt", []byte("\xca\xe1\xeb\xe7\xec\xdd\xf1\xe1"), true}, {".fb2", []byte("<?xml version=\"1.0\"?><FictionBook>"), true}, {".cbr", []byte("Rar!\x1a\x07\x01\x00"), true}, {".exe", []byte("MZ"), false}} {
		f := filepath.Join(d, fmt.Sprint(i, x.ext))
		os.WriteFile(f, x.b, 0o644)
		if looksRight(f, x.ext) != x.good {
			t.Error(i, x.ext, "expected", x.good)
		}
	}
}
