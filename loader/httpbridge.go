package main

// The bridge over plain web requests, for executors whose WebSocket can't reach the app (some on
// macOS): the bridge opens a session, sends its messages in batches, and long-polls for the app's.
// To the rest of the app it's a connection like any other.

import (
	"bytes"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"sync"
	"time"
)

type httpPipe struct {
	mu       sync.Mutex
	inbox    chan []byte
	outbox   [][]byte
	size     int
	wake     chan struct{}
	closed   bool
	lastSeen time.Time
}

func (p *httpPipe) push(msg []byte) error {
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.closed {
		return errors.New("closed")
	}
	p.outbox = append(p.outbox, append([]byte(nil), msg...))
	p.size += len(msg)
	for p.size > 16<<20 && len(p.outbox) > 1 { // the bridge stopped reading: keep the newest
		p.size -= len(p.outbox[0])
		p.outbox = p.outbox[1:]
	}
	select {
	case p.wake <- struct{}{}:
	default:
	}
	return nil
}

func (p *httpPipe) next() ([]byte, error) {
	msg, ok := <-p.inbox
	if !ok {
		return nil, io.EOF
	}
	return msg, nil
}

func (p *httpPipe) close() {
	p.mu.Lock()
	defer p.mu.Unlock()
	if !p.closed {
		p.closed = true
		close(p.inbox)
		select {
		case p.wake <- struct{}{}:
		default:
		}
	}
}

var httpBridges = struct {
	sync.Mutex
	m map[string]*WSConn
}{m: map[string]*WSConn{}}

func httpBridge(r *http.Request) *WSConn {
	httpBridges.Lock()
	defer httpBridges.Unlock()
	return httpBridges.m[r.URL.Query().Get("id")]
}

func serveHTTPBridge(mux *http.ServeMux, hub *Hub) {
	open := func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || !bridgeOriginOK(r) {
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		b := make([]byte, 12)
		rand.Read(b)
		id := hex.EncodeToString(b)
		pipe := &httpPipe{inbox: make(chan []byte, 256), wake: make(chan struct{}, 1), lastSeen: time.Now()}
		conn := &WSConn{virtual: pipe}
		httpBridges.Lock()
		httpBridges.m[id] = conn
		httpBridges.Unlock()
		coverNote("bridge connected over web requests")
		go func() {
			hub.handleGame(conn, false, "this PC")
			httpBridges.Lock()
			delete(httpBridges.m, id)
			httpBridges.Unlock()
		}()
		// gone quiet (Roblox closed): end it
		go func() {
			for {
				time.Sleep(5 * time.Second)
				pipe.mu.Lock()
				idle, closed := time.Since(pipe.lastSeen), pipe.closed
				pipe.mu.Unlock()
				if closed {
					return
				}
				if idle > 40*time.Second {
					pipe.close()
					return
				}
			}
		}()
		w.Header().Set("Content-Type", "application/json")
		json.NewEncoder(w).Encode(map[string]string{"id": id})
	}
	// the bridge's messages: a JSON array of them
	send := func(w http.ResponseWriter, r *http.Request) {
		conn := httpBridge(r)
		if conn == nil || r.Method != http.MethodPost {
			http.Error(w, "gone", http.StatusGone)
			return
		}
		body, err := io.ReadAll(io.LimitReader(r.Body, maxMessage))
		var list []json.RawMessage
		if err != nil || json.Unmarshal(body, &list) != nil {
			http.Error(w, "bad batch", http.StatusBadRequest)
			return
		}
		p := conn.virtual
		p.mu.Lock()
		p.lastSeen = time.Now()
		closed := p.closed
		p.mu.Unlock()
		if closed {
			http.Error(w, "gone", http.StatusGone)
			return
		}
		for _, m := range list {
			select {
			case p.inbox <- []byte(m):
			case <-time.After(10 * time.Second):
				http.Error(w, "busy", http.StatusServiceUnavailable)
				return
			}
		}
		w.WriteHeader(http.StatusNoContent)
	}
	// the app's messages for the bridge: waits up to 15 s for some; one per line
	poll := func(w http.ResponseWriter, r *http.Request) {
		conn := httpBridge(r)
		if conn == nil {
			http.Error(w, "gone", http.StatusGone)
			return
		}
		p := conn.virtual
		deadline := time.After(15 * time.Second)
		for {
			p.mu.Lock()
			p.lastSeen = time.Now()
			if p.closed {
				p.mu.Unlock()
				http.Error(w, "gone", http.StatusGone)
				return
			}
			if len(p.outbox) > 0 {
				var buf bytes.Buffer
				for _, m := range p.outbox {
					buf.Write(m)
					buf.WriteByte('\n')
				}
				p.outbox, p.size = nil, 0
				p.mu.Unlock()
				w.Header().Set("Content-Type", "text/plain")
				w.Write(buf.Bytes())
				return
			}
			p.mu.Unlock()
			select {
			case <-p.wake:
			case <-deadline:
				w.WriteHeader(http.StatusOK) // nothing yet: ask again
				return
			case <-r.Context().Done():
				return
			}
		}
	}
	mux.HandleFunc("/bridge/open", open)
	mux.HandleFunc("/bridge/send", send)
	mux.HandleFunc("/bridge/poll", poll)
}
