package main

import (
	"context"
	"io"
	"log/slog"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"sort"
	"sync"
	"time"

	"github.com/anacrolix/dht/v2"
	"github.com/anacrolix/go-utp"
	"github.com/anacrolix/log"
	"github.com/anacrolix/torrent"
	pp "github.com/anacrolix/torrent/peer_protocol"
	"github.com/anacrolix/torrent/storage"
	"golang.org/x/time/rate"
)

// Swarm is the torrent program of one download.
type Swarm struct {
	client  *torrent.Client
	dht     *dht.Server
	closers []io.Closer
	seen    seenAs
}

// seenAs keeps under which address the other people of a torrent see this computer. They say it
// themselves when a connection opens, so it is proof and not a guess. One of them may lie, so the
// address that most of them say counts.
type seenAs struct {
	mu  sync.Mutex
	all map[string]int
}

func (s *seenAs) add(ip net.IP) {
	a, ok := netip.AddrFromSlice(ip)
	if a = a.Unmap(); !ok || a.IsUnspecified() {
		return
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.all == nil {
		s.all = map[string]int{}
	}
	if _, old := s.all[a.String()]; old || len(s.all) < 200 {
		s.all[a.String()]++
	}
}

// top is the address, how many said it, and other addresses that at least three of them said.
func (s *seenAs) top() (ip string, by int, others []string) {
	s.mu.Lock()
	defer s.mu.Unlock()
	for a, n := range s.all {
		if n > by || (n == by && a < ip) {
			ip, by = a, n
		}
	}
	for a, n := range s.all {
		if a != ip && n >= 3 {
			others = append(others, a)
		}
	}
	sort.Strings(others)
	return
}

type peerDialer struct{ n Network }

func (d peerDialer) Dial(ctx context.Context, addr string) (net.Conn, error) {
	return d.n.Dial(ctx, "tcp", addr)
}
func (d peerDialer) DialerNetwork() string { return "tcp" }

// utpDialer reaches people that TCP does not reach. TCP is quicker where both work, so it gets a head start.
type utpDialer struct{ s utp.Socket }

func (d utpDialer) Dial(ctx context.Context, addr string) (net.Conn, error) {
	select {
	case <-time.After(700 * time.Millisecond):
	case <-ctx.Done():
		return nil, ctx.Err()
	}
	return d.s.DialContext(ctx, "udp", addr)
}
func (d utpDialer) DialerNetwork() string { return "udp" }

// addUTP uses one more packet socket of the chosen network, so it can't go another way either.
func (w *Swarm) addUTP(n Network) {
	pc, err := n.ListenPacket("udp4", "")
	if err != nil {
		return
	}
	s, err := utp.NewSocketFromPacketConn(pc)
	if err != nil {
		pc.Close()
		return
	}
	w.closers = append(w.closers, s)
	w.client.AddDialer(utpDialer{s})
}

// newSwarm opens the torrent program with its files in dir.
func newSwarm(n Network, dir string) (*Swarm, error) {
	w := &Swarm{}
	c := torrent.NewDefaultClientConfig()
	c.DataDir = dir
	// What is on the disk is checked again at every start, so a power cut can't leave a damaged book.
	files := storage.NewFileWithCompletion(dir, storage.NewMapPieceCompletion())
	c.DefaultStorage = files
	c.Logger = log.Default.FilterLevel(log.Disabled)
	c.Slogger = slog.New(slog.DiscardHandler)
	c.UploadRateLimiter = rate.NewLimiter(512<<10, 1<<20)
	// Most addresses in a torrent are switched off or behind a router, and each of them holds a place for seconds. With the
	// 25 places of the library only a few people a second are tried. Usual torrent programs also try about 30 a second.
	// More than 60 places made no measurable difference.
	c.EstablishedConnsPerTorrent, c.HalfOpenConnsPerTorrent, c.TotalHalfOpenConns = 60, 60, 60
	c.DialRateLimiter = rate.NewLimiter(30, 30)
	c.DisableWebtorrent = true
	c.LocalServiceDiscovery = nil
	c.HTTPProxy = func(*http.Request) (*url.URL, error) { return nil, nil }
	c.HTTPDialContext = n.Dial
	c.TrackerDialContext = n.Dial
	c.TrackerListenPacket = n.ListenPacket
	c.ListenPort = 0
	c.Callbacks.ReadExtendedHandshake = func(_ *torrent.PeerConn, m *pp.ExtendedHandshakeMessage) { w.seen.add(net.IP(m.YourIp)) }
	if !n.Direct() {
		// The library must not open anything by itself.
		c.DisableTCP, c.DisableUTP, c.NoDHT, c.NoDefaultPortForwarding = true, true, true, true
		c.AcceptPeerConnections = false
		c.ListenPacket = n.ListenPacket
	}
	cl, err := torrent.NewClient(c)
	if err != nil {
		files.Close()
		return nil, err
	}
	w.client = cl
	w.closers = append(w.closers, files)
	if !n.Direct() {
		cl.AddDialer(peerDialer{n})
		w.addUTP(n)
		if pc, err := n.ListenPacket("udp4", ""); err == nil {
			dc := dht.NewDefaultServerConfig()
			dc.Conn = pc
			dc.Logger = log.Default.FilterLevel(log.Disabled)
			dc.StartingNodes = func() ([]dht.Addr, error) { return dht.GlobalBootstrapAddrs("udp4") }
			if s, err := dht.NewServer(dc); err == nil {
				w.dht = s
				cl.AddDhtServer(torrent.AnacrolixDhtServerWrapper{Server: s})
				go s.Bootstrap()
			} else {
				pc.Close()
			}
		}
	}
	return w, nil
}

// shut ends the torrent and leaves its files.
func (w *Swarm) shut() {
	if w.dht != nil {
		w.dht.Close()
	}
	w.client.Close()
	for _, c := range w.closers {
		c.Close()
	}
}
