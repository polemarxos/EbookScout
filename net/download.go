package main

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"path"
	"path/filepath"
	"regexp"
	"strconv"
	"strings"
	"sync"
	"time"

	"github.com/anacrolix/torrent"
	"github.com/anacrolix/torrent/metainfo"
)

// Entry is one book of a torrent.
type Entry struct {
	Index int    `json:"index"`
	Path  string `json:"path"`
	Size  int64  `json:"size"`
}

// Job is one book that is downloaded to keep. A torrent can hold hundreds of them, so after its list
// has come the app says which one it wants, and only that one is asked for. Its parts wait in a hidden folder next to
// the final place, so a download goes on where it stopped, and finishing is only a rename.
type Job struct {
	ID      string  `json:"id"`
	State   string  `json:"state"` // finding, choosing, loading, done, error
	Error   string  `json:"error"`
	Detail  string  `json:"detail"`
	File    string  `json:"file"` // full path when done
	Size    int64   `json:"size"`
	Have    int64   `json:"have"`
	Speed   int64   `json:"speed"`
	Peers   int     `json:"peers"`
	Books   []Entry `json:"books"` // while choosing
	chosen  chan int
	w       *Swarm
	dir     string
	stop    chan struct{}
	stopped chan struct{}
	once    sync.Once
}

type addRequest struct {
	Magnet  string   `json:"magnet"`
	Torrent []byte   `json:"torrent"` // base64 in JSON
	Free    int64    `json:"free"`    // free bytes on the disk, 0 = unknown
	Peers   []string `json:"peers"`
	File    string   `json:"file"` // path inside the torrent, when it was chosen before
	ID      string   `json:"id"`
	Folder  string   `json:"folder"`
	Name    string   `json:"name"`  // without extension
	Audio   bool     `json:"audio"` // an audiobook: all parts of it are taken
	List    string   `json:"list"`  // ending of the playlist that is written for many parts
}

var goodID = regexp.MustCompile(`^[a-z0-9]{6,40}$`)

func (a *App) set(j *Job, f func()) { a.mu.Lock(); f(); a.mu.Unlock() }

// add starts a download, or goes on with one whose parts are already there. It answers at once.
func (a *App) add(w http.ResponseWriter, r *http.Request) {
	var q addRequest
	if json.NewDecoder(io.LimitReader(r.Body, 64<<20)).Decode(&q) != nil || !goodID.MatchString(q.ID) || !filepath.IsAbs(q.Folder) ||
		q.Name == "" || q.Name == "." || q.Name == ".." || strings.ContainsAny(q.Name, "/\\\x00") {
		reply(w, 400, map[string]string{"error": "request"})
		return
	}
	a.mu.Lock()
	old := a.jobs[q.ID]
	if old != nil && old.State != "error" {
		a.mu.Unlock()
		reply(w, 200, map[string]bool{"ok": true})
		return
	}
	j := &Job{ID: q.ID, State: "finding", dir: filepath.Join(q.Folder, ".ebookscout-"+q.ID), chosen: make(chan int, 1), stop: make(chan struct{}), stopped: make(chan struct{})}
	a.jobs[q.ID] = j
	a.mu.Unlock()
	go func() {
		defer close(j.stopped)
		if old != nil {
			<-old.stopped // its files must be free first
		}
		code, err := a.download(j, q)
		if code != "" {
			logf("download %s: %s %v", j.ID, code, err)
			a.set(j, func() {
				j.State, j.Error, j.Speed, j.Peers = "error", code, 0, 0
				if err != nil {
					j.Detail = err.Error()
				}
			})
		}
	}()
	reply(w, 200, map[string]bool{"ok": true})
}

func (a *App) download(j *Job, q addRequest) (string, error) {
	_, err := os.Stat(j.dir)
	resumed := err == nil
	if err := os.MkdirAll(j.dir, 0o755); err != nil {
		return "folder", err
	}
	w, err := newSwarm(a.net, j.dir)
	if err != nil {
		return "engine", err
	}
	a.set(j, func() { j.w = w })
	open := true
	end := func() {
		if open {
			open = false
			w.shut()
		}
	}
	defer end()
	var t *torrent.Torrent
	if q.Magnet != "" {
		t, err = w.client.AddMagnet(q.Magnet)
	} else {
		var mi *metainfo.MetaInfo
		if mi, err = metainfo.Load(bytes.NewReader(q.Torrent)); err == nil {
			t, err = w.client.AddTorrent(mi)
		}
	}
	if err != nil {
		return "torrent", err
	}
	broken := make(chan error, 1)
	t.SetOnWriteChunkError(func(err error) {
		select {
		case broken <- err:
		default:
		}
	})
	for _, p := range q.Peers {
		t.AddPeers([]torrent.PeerInfo{{Addr: torrent.StringAddr(p), Trusted: true}})
	}
	tick := time.NewTicker(time.Second)
	defer tick.Stop()
	for found := false; !found; {
		select {
		case <-t.GotInfo():
			found = true
		case <-tick.C:
			a.set(j, func() { j.Peers = t.Stats().ActivePeers })
		case <-j.stop:
			return "", nil
		}
	}
	var list []Entry
	var sets []Set
	pick := -1
	for n, f := range t.Files() {
		if f.Length() > 0 && (!q.Audio && isBook(f.Path()) || q.Audio && isAudio(f.Path())) {
			list = append(list, Entry{n, f.Path(), f.Length()})
		}
	}
	if q.Audio {
		sets = audioSets(list)
		list = nil
		for _, s := range sets {
			list = append(list, s.Entry)
		}
	} else {
		for _, e := range list {
			sets = append(sets, Set{Entry: e, files: []int{e.Index}, names: []string{path.Base(e.Path)}})
		}
	}
	if len(list) == 0 {
		return "nobook", nil
	}
	for n, e := range list {
		if e.Path == q.File {
			pick = n
		}
	}
	if pick < 0 {
		a.set(j, func() { j.State, j.Books = "choosing", list })
		select {
		case i := <-j.chosen:
			for n, e := range list {
				if e.Index == i {
					pick = n
				}
			}
		case <-j.stop:
			return "", nil
		}
	}
	set := sets[pick]
	if q.Free <= 0 {
		q.Free = roomIn(j.dir)
	}
	if !resumed && q.Free > 0 && q.Free < set.Size+50_000_000 {
		return "space", nil
	}
	var files []*torrent.File
	for _, n := range set.files {
		files = append(files, t.Files()[n])
	}
	have := func() (n int64) {
		for _, f := range files {
			n += f.BytesCompleted()
		}
		return
	}
	a.set(j, func() { j.State, j.Size, j.Books = "loading", set.Size, nil })
	if resumed { // first see which parts are good, so that they are not asked for again
		ctx, cancel := context.WithCancel(context.Background())
		go func() {
			select {
			case <-j.stop:
				cancel()
			case <-ctx.Done():
			}
		}()
		for _, f := range files {
			for n := f.BeginPieceIndex(); n < f.EndPieceIndex() && ctx.Err() == nil; n++ {
				t.Piece(n).VerifyDataContext(ctx)
				a.set(j, func() { j.Have = have() })
			}
		}
		cancel()
	}
	for _, f := range files {
		f.Download()
	}
	logf("download %s: %d books, takes one of %d KB in %d files, has %d KB", j.ID, len(list), set.Size>>10, len(files), have()>>10)
	last, at, noted := int64(0), time.Now(), time.Now()
	for have() < set.Size {
		select {
		case <-tick.C:
			s := t.Stats()
			got := s.BytesReadData.Int64()
			a.set(j, func() {
				j.Have, j.Peers = have(), s.ActivePeers
				j.Speed = int64(float64(got-last) / time.Since(at).Seconds())
			})
			if time.Since(noted) > time.Minute {
				logf("download %s: %d%%, %d of %d known peers, %d KB/s", j.ID, have()*100/set.Size, s.ActivePeers, s.TotalPeers, int64(float64(got-last)/time.Since(at).Seconds())>>10)
				noted = time.Now()
			}
			last, at = got, time.Now()
		case err := <-broken:
			return "disk", err
		case <-j.stop:
			return "", nil
		}
	}
	end()
	var from []string
	for _, f := range files {
		p := filepath.Join(j.dir, filepath.FromSlash(f.Path()))
		if _, err := os.Stat(p); err != nil {
			p += ".part"
		}
		ext := strings.ToLower(path.Ext(f.Path()))
		if !q.Audio && !looksRight(p, ext) || q.Audio && !soundsRight(p, ext) {
			removeAll(j.dir)
			return "notbook", nil
		}
		from = append(from, p)
	}
	var to string
	if len(from) == 1 {
		to, err = place(from[0], q.Folder, q.Name, strings.ToLower(path.Ext(files[0].Path())))
	} else {
		if q.List != "txt" {
			q.List = "m3u8"
		}
		to, err = gather(j.dir, q.Folder, q.Name, q.List, from, set.names)
	}
	if err != nil {
		return "disk", err
	}
	removeAll(j.dir)
	logf("download %s: done", j.ID)
	a.set(j, func() { j.State, j.File, j.Have, j.Speed, j.Peers = "done", to, j.Size, 0, 0 })
	return "", nil
}

// place gives the finished book its name. It never replaces a file that is already there.
func place(from, folder, name, ext string) (string, error) {
	to := filepath.Join(folder, name+ext)
	for n := 2; ; n++ {
		if _, err := os.Lstat(to); errors.Is(err, os.ErrNotExist) {
			break
		}
		if n > 99 {
			return "", fmt.Errorf("%s exists", to)
		}
		to = filepath.Join(folder, fmt.Sprintf("%s (%d)%s", name, n, ext))
	}
	return to, patientRename(from, to)
}

func patientRename(from, to string) (err error) {
	for i := 0; i < 40; i++ { // an antivirus can hold a new file for a moment
		if err = os.Rename(from, to); err == nil {
			return nil
		}
		time.Sleep(250 * time.Millisecond)
	}
	return err
}

func removeAll(dir string) {
	for i := 0; i < 15; i++ {
		if os.RemoveAll(dir) == nil {
			return
		}
		time.Sleep(200 * time.Millisecond)
	}
}

func (a *App) list(w http.ResponseWriter, r *http.Request) {
	a.mu.Lock()
	all := make([]map[string]any, 0, len(a.jobs))
	for _, j := range a.jobs {
		seen, by, others := "", 0, []string(nil)
		if j.w != nil {
			seen, by, others = j.w.seen.top()
		}
		all = append(all, map[string]any{"books": append([]Entry{}, j.Books...), "seen": seen, "seenBy": by, "others": strings.Join(others, ", "), "id": j.ID, "state": j.State, "error": j.Error, "detail": j.Detail, "file": j.File, "size": j.Size, "have": j.Have, "speed": j.Speed, "peers": j.Peers})
	}
	a.mu.Unlock()
	reply(w, 200, map[string]any{"jobs": all})
}

// choose answers a job that waits with the list of its books.
func (a *App) choose(w http.ResponseWriter, r *http.Request) {
	n, err := strconv.Atoi(r.URL.Query().Get("index"))
	a.mu.Lock()
	j := a.jobs[r.URL.Query().Get("id")]
	good := false
	if j != nil && err == nil && j.State == "choosing" {
		for _, b := range j.Books {
			good = good || b.Index == n
		}
	}
	a.mu.Unlock()
	if !good {
		reply(w, 400, map[string]string{"error": "request"})
		return
	}
	select {
	case j.chosen <- n:
	default:
	}
	reply(w, 200, map[string]bool{"ok": true})
}

// drop stops a download. delete=1 also removes its parts; a finished book stays.
func (a *App) drop(w http.ResponseWriter, r *http.Request) {
	id := r.URL.Query().Get("id")
	a.mu.Lock()
	j := a.jobs[id]
	delete(a.jobs, id)
	a.mu.Unlock()
	if j != nil {
		j.once.Do(func() { close(j.stop) })
		<-j.stopped
	}
	if folder := r.URL.Query().Get("folder"); r.URL.Query().Get("delete") == "1" && goodID.MatchString(id) && filepath.IsAbs(folder) {
		removeAll(filepath.Join(folder, ".ebookscout-"+id))
	}
	reply(w, 200, map[string]bool{"ok": true})
}

func (a *App) stopJobs() {
	a.mu.Lock()
	var all []*Job
	for _, j := range a.jobs {
		all = append(all, j)
	}
	a.mu.Unlock()
	for _, j := range all {
		j.once.Do(func() { close(j.stop) })
	}
	late := time.After(3 * time.Second)
	for _, j := range all {
		select {
		case <-j.stopped:
		case <-late:
			return
		}
	}
}
