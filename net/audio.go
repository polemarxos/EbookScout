package main

import (
	"bytes"
	"io"
	"os"
	"path"
	"path/filepath"
	"regexp"
	"sort"
	"strings"
)

// The kinds of files that count as parts of an audiobook.
var audioExt = map[string]bool{".mp3": true, ".m4b": true, ".m4a": true, ".aac": true, ".ogg": true, ".opus": true, ".flac": true, ".wma": true, ".wav": true}

func isAudio(p string) bool { return audioExt[strings.ToLower(path.Ext(p))] }

// A folder that is only a piece of the book above it.
var disc = regexp.MustCompile(`(?i)^(?:(?:cd|disc|disk|dvd|part|side|μέρος|μερος)[ _.\-]*)?\d+$`)
var digits = regexp.MustCompile(`\d+`)

// Set is one book of a torrent: one file, or the many parts of an audiobook.
type Set struct {
	Entry
	files []int
	names []string // the file names of the parts, in the order in which they are heard
}

// audioSets puts the parts of every audiobook together. A folder with one kind of files is one book, and its discs belong to it.
// Its path is written like a file, "Author/Title.mp3", so that the app reads title and format from it as from any other.
func audioSets(all []Entry) []Set {
	groups, order := map[string][]Entry{}, []string(nil)
	for _, e := range all {
		dir := path.Dir(e.Path)
		for strings.Contains(dir, "/") && disc.MatchString(path.Base(dir)) {
			dir = path.Dir(dir)
		}
		if dir == "." {
			dir = ""
		}
		k := dir + "\x00" + strings.ToLower(path.Ext(e.Path))
		if groups[k] == nil {
			order = append(order, k)
		}
		groups[k] = append(groups[k], e)
	}
	var sets []Set
	for _, k := range order {
		g := groups[k]
		dir, ext, _ := strings.Cut(k, "\x00")
		// An .m4b is most often a whole book. Some of them side by side are parts only when their names differ just in the number.
		if len(g) == 1 || ext == ".m4b" && differ(g) || dir == "" {
			for _, e := range g {
				sets = append(sets, Set{Entry: e, files: []int{e.Index}, names: []string{path.Base(e.Path)}})
			}
			continue
		}
		sort.SliceStable(g, func(a, b int) bool { return natural(g[a].Path, g[b].Path) })
		s := Set{Entry: Entry{Index: g[0].Index, Path: dir + ext}}
		for _, e := range g {
			s.Size += e.Size
			s.files = append(s.files, e.Index)
			s.names = append(s.names, strings.ReplaceAll(strings.TrimPrefix(e.Path, dir+"/"), "/", " - "))
		}
		sets = append(sets, s)
	}
	return sets
}

func differ(g []Entry) bool {
	first := digits.ReplaceAllString(strings.ToLower(path.Base(g[0].Path)), "")
	for _, e := range g {
		if digits.ReplaceAllString(strings.ToLower(path.Base(e.Path)), "") != first {
			return true
		}
	}
	return false
}

// natural is the order of a person: chapter 2 comes before chapter 10.
func natural(a, b string) bool {
	a, b = strings.ToLower(a), strings.ToLower(b)
	for a != "" && b != "" {
		x, y := lead(a), lead(b)
		if x != "" && y != "" {
			m, n := strings.TrimLeft(x, "0"), strings.TrimLeft(y, "0")
			if len(m) != len(n) {
				return len(m) < len(n)
			}
			if m != n {
				return m < n
			}
			a, b = a[len(x):], b[len(y):]
			continue
		}
		if a[0] != b[0] {
			return a[0] < b[0]
		}
		a, b = a[1:], b[1:]
	}
	return len(a) < len(b)
}

func lead(s string) string {
	i := 0
	for i < len(s) && s[i] >= '0' && s[i] <= '9' {
		i++
	}
	return s[:i]
}

// soundsRight says whether a file really is sound of this kind.
func soundsRight(file, ext string) bool {
	f, err := os.Open(file)
	if err != nil {
		return false
	}
	defer f.Close()
	b := make([]byte, 16)
	if n, _ := io.ReadFull(f, b); n < 12 {
		return false
	}
	starts := func(s string) bool { return bytes.HasPrefix(b, []byte(s)) }
	switch ext {
	case ".mp3", ".aac":
		return starts("ID3") || b[0] == 0xff && b[1]&0xe0 == 0xe0 || blank(b)
	case ".m4b", ".m4a":
		return string(b[4:8]) == "ftyp"
	case ".ogg", ".opus":
		return starts("OggS")
	case ".flac":
		return starts("fLaC") || starts("ID3")
	case ".wma":
		return starts("\x30\x26\xb2\x75")
	case ".wav":
		return starts("RIFF") && string(b[8:12]) == "WAVE"
	}
	return false
}

// Some recordings begin with a little empty space before the sound.
func blank(b []byte) bool { return len(bytes.Trim(b, "\x00")) == 0 }

// gather puts the parts into one folder with a playlist, and gives back the playlist. Names in it have no folder, so it can be moved.
func gather(dir, folder, name, list string, from, names []string) (string, error) {
	ready := filepath.Join(dir, "~ready")
	os.RemoveAll(ready)
	if err := os.MkdirAll(ready, 0o755); err != nil {
		return "", err
	}
	var text strings.Builder
	if list == "m3u8" {
		text.WriteString("#EXTM3U\r\n")
	}
	for i := range from {
		if err := patientRename(from[i], filepath.Join(ready, names[i])); err != nil {
			return "", err
		}
		text.WriteString(names[i] + "\r\n")
	}
	if err := os.WriteFile(filepath.Join(ready, name+"."+list), []byte(text.String()), 0o644); err != nil {
		return "", err
	}
	to, err := place(ready, folder, name, "")
	if err != nil {
		return "", err
	}
	return filepath.Join(to, name+"."+list), nil
}
