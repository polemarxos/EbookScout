package main

import "path/filepath"

// roomIn is the free space where the folder is or will be, 0 when it can't be found out.
func roomIn(dir string) int64 {
	for {
		if n, err := freeSpace(dir); err == nil {
			return n
		}
		up := filepath.Dir(dir)
		if up == dir {
			return 0
		}
		dir = up
	}
}
