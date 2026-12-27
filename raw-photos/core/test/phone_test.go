// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

// Syncs Rawzy Companion's own code with the phone's server. Copy this file into core/ of rawzy-companion and run
//
//	SERVER=<built Tests.dll> go test -run "^TestPhone$" -v .
package main

import (
	"bufio"
	"bytes"
	"context"
	"io"
	"math/rand"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

func TestPhone(t *testing.T) {
	const size = 27 << 20
	from, to := t.TempDir(), t.TempDir()
	photo := make([]byte, size)
	rand.New(rand.NewSource(1)).Read(photo)
	for _, name := range []string{"a.dng", "b.dng"} {
		if err := os.WriteFile(filepath.Join(from, name), photo, 0o644); err != nil {
			t.Fatal(err)
		}
	}
	server := exec.Command("dotnet", os.Getenv("SERVER"), "serve", from, "8196")
	in, _ := server.StdinPipe()
	out, _ := server.StdoutPipe()
	server.Stderr = os.Stderr
	if err := server.Start(); err != nil {
		t.Fatal(err)
	}
	defer func() { server.Process.Kill(); server.Wait() }()
	lines := bufio.NewScanner(out)
	wait := func(want string) {
		for lines.Scan() {
			if strings.HasPrefix(lines.Text(), want) {
				return
			}
		}
		t.Fatal("the server didn't say " + want)
	}
	wait("ready")
	key, other := strings.Repeat("01", 32), strings.Repeat("02", 32)
	io.WriteString(in, "rawzy:link?key="+key+"&name=PC\n7\n") // links, and clears after 7 days
	wait("clearing: 7")
	go io.Copy(io.Discard, out)

	// a network that breaks once, in the middle of the first photo
	l, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer l.Close()
	var sent atomic.Int64
	var broke atomic.Bool
	go func() {
		for {
			c, err := l.Accept()
			if err != nil {
				return
			}
			go func() {
				defer c.Close()
				s, err := net.Dial("tcp", "127.0.0.1:8196")
				if err != nil {
					return
				}
				defer s.Close()
				go func() { io.Copy(s, c); s.Close() }()
				b := make([]byte, 32<<10)
				for {
					n, err := s.Read(b)
					if sent.Add(int64(n)) > size*2/3 && broke.CompareAndSwap(false, true) {
						return
					}
					if _, e := c.Write(b[:n]); err != nil || e != nil {
						return
					}
				}
			}()
		}
	}()
	base := "http://" + l.Addr().String()

	if p, err := hello(context.Background(), base, other); err != nil || p.known {
		t.Fatal("answered a computer that isn't linked", err)
	}
	p, err := hello(context.Background(), base, key)
	if err != nil || !p.known {
		t.Fatal("didn't answer the linked computer", err)
	}
	photos, err := p.list()
	if err != nil || len(photos) != 2 {
		t.Fatal(photos, err)
	}
	if _, err := syncTo(to, p, photos, nil, func(progress) {}); !phoneLeft(err) {
		t.Fatal("the break wasn't noticed", err)
	}
	if n, err := syncTo(to, p, photos, nil, func(progress) {}); n != (tally{photos: 2}) || err != nil {
		t.Fatal(n, err)
	}
	if n := sent.Load(); n > size*2+size/4 {
		t.Errorf("started over after the break: %d MB sent", n>>20)
	}
	for _, ph := range photos {
		if b, _ := os.ReadFile(filepath.Join(to, ph.Name)); !bytes.Equal(b, photo) {
			t.Error("not the same:", ph.Name)
		}
	}
	photos, _ = p.list()
	for _, ph := range photos {
		if ph.Copied == nil || !*ph.Copied {
			t.Error("not known as copied:", ph.Name)
		}
	}

	c, err := net.Dial("tcp", "127.0.0.1:8196")
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	c.SetDeadline(time.Now().Add(5 * time.Second))
	io.WriteString(c, "GET /api/list HTTP/1.1\r\nHost: phone\r\n\r\n")
	if b, _ := io.ReadAll(c); len(b) > 0 {
		t.Errorf("answered without encryption: %q", b)
	}
}
