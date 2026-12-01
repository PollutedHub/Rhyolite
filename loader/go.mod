module rhyoliteloader

go 1.24

require github.com/ebitengine/purego v0.8.4

// macOS only: calls Apple's frameworks (the app's own window) without a C compiler
replace github.com/ebitengine/purego => ./third_party/purego
