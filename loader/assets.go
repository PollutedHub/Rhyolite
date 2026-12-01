package main

// /asset/<id>: Roblox images for the live view. The app page can't load rbxassetid images
// itself, so this fetches the asset's thumbnail from Roblox and caches it.

import (
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"sync"
	"time"
)

var assetCache sync.Map // id -> []byte (nil entry = failed)
var assetClient = &http.Client{Timeout: 15 * time.Second}

func fetchThumbnail(id string) ([]byte, error) {
	api := fmt.Sprintf("https://thumbnails.roblox.com/v1/assets?assetIds=%s&returnPolicy=PlaceHolder&size=420x420&format=Png&isCircular=false", id)
	var imageURL string
	for attempt := 0; attempt < 4 && imageURL == ""; attempt++ {
		resp, err := assetClient.Get(api)
		if err != nil {
			return nil, err
		}
		var body struct {
			Data []struct {
				State    string `json:"state"`
				ImageURL string `json:"imageUrl"`
			} `json:"data"`
		}
		err = json.NewDecoder(io.LimitReader(resp.Body, 1<<16)).Decode(&body)
		resp.Body.Close()
		if err != nil || len(body.Data) == 0 {
			return nil, fmt.Errorf("no thumbnail")
		}
		if body.Data[0].State == "Completed" {
			imageURL = body.Data[0].ImageURL
		} else {
			time.Sleep(time.Second) // Roblox is still rendering it
		}
	}
	parsed, err := url.Parse(imageURL)
	if err != nil || parsed.Scheme != "https" || !strings.HasSuffix(parsed.Hostname(), ".rbxcdn.com") {
		return nil, fmt.Errorf("unexpected image url")
	}
	resp, err := assetClient.Get(imageURL)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("image: %s", resp.Status)
	}
	return io.ReadAll(io.LimitReader(resp.Body, 8<<20))
}

func serveAsset(w http.ResponseWriter, r *http.Request) {
	id := strings.TrimPrefix(r.URL.Path, "/asset/")
	if _, err := strconv.ParseUint(id, 10, 64); err != nil || len(id) > 20 {
		http.NotFound(w, r)
		return
	}
	if cached, ok := assetCache.Load(id); ok {
		if data, _ := cached.([]byte); data != nil {
			w.Header().Set("Content-Type", "image/png")
			w.Header().Set("Cache-Control", "max-age=86400")
			w.Write(data)
			return
		}
		http.NotFound(w, r)
		return
	}
	data, err := fetchThumbnail(id)
	if err != nil {
		assetCache.Store(id, []byte(nil))
		http.NotFound(w, r)
		return
	}
	assetCache.Store(id, data)
	w.Header().Set("Content-Type", "image/png")
	w.Header().Set("Cache-Control", "max-age=86400")
	w.Write(data)
}
