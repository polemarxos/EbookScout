package main

import (
	"archive/zip"
	"bytes"
	"io"
	"os"
	"path"
	"strings"
	"unicode/utf8"
)

// The kinds of files that count as books. Nothing else of a torrent is ever downloaded.
var bookExt = map[string]bool{".epub": true, ".pdf": true, ".mobi": true, ".azw3": true, ".azw": true, ".fb2": true, ".txt": true, ".rtf": true, ".djvu": true, ".cbz": true, ".cbr": true}

func isBook(p string) bool { return bookExt[strings.ToLower(path.Ext(p))] }

// looksRight says whether the content of a file is what its name promises. A program that is
// only called .epub does not pass.
func looksRight(file, ext string) bool {
	f, err := os.Open(file)
	if err != nil {
		return false
	}
	defer f.Close()
	head := make([]byte, 4096)
	n, _ := io.ReadFull(f, head)
	head = head[:n]
	starts := func(s string) bool { return bytes.HasPrefix(head, []byte(s)) }
	switch ext {
	case ".epub":
		return zipHas(file, func(name string) bool { return strings.EqualFold(name, "META-INF/container.xml") })
	case ".cbz":
		return zipHas(file, func(name string) bool {
			switch strings.ToLower(path.Ext(name)) {
			case ".jpg", ".jpeg", ".png", ".webp", ".gif":
				return true
			}
			return false
		})
	case ".cbr":
		return starts("Rar!\x1a\x07")
	case ".pdf":
		return bytes.Contains(head[:min(n, 1024)], []byte("%PDF-"))
	case ".mobi", ".azw", ".azw3":
		return n > 68 && (string(head[60:68]) == "BOOKMOBI" || string(head[60:68]) == "TEXtREAd") || starts("\xeaDRMION\xee")
	case ".djvu":
		return starts("AT&TFORM")
	case ".rtf":
		return starts("{\\rtf")
	case ".fb2":
		return bytes.Contains(head, []byte("<FictionBook"))
	case ".txt":
		return n > 0 && plain(head, n == 4096)
	}
	return false
}

func zipHas(file string, want func(string) bool) bool {
	z, err := zip.OpenReader(file)
	if err != nil {
		return false
	}
	defer z.Close()
	for _, f := range z.File {
		if want(strings.ReplaceAll(f.Name, "\\", "/")) {
			return true
		}
	}
	return false
}

// plain is text in UTF-8, in UTF-16 with its mark, or in an old one-byte alphabet.
func plain(b []byte, cut bool) bool {
	if bytes.HasPrefix(b, []byte("\xff\xfe")) || bytes.HasPrefix(b, []byte("\xfe\xff")) {
		return true
	}
	if bytes.HasPrefix(b, []byte("MZ")) && bytes.IndexByte(b, 0) >= 0 {
		return false
	}
	if cut { // the last letter may be cut in half
		for i := 0; i < 3 && len(b) > 0 && !utf8.Valid(b); i++ {
			b = b[:len(b)-1]
		}
	}
	for _, c := range b {
		if c < 32 && c != '\t' && c != '\n' && c != '\r' && c != '\f' && c != 0x1a {
			return false
		}
	}
	return true
}
