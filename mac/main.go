package main

import (
	"os"
	"runtime"
)

// The main goroutine stays on the main thread: macOS wants its event loop there (see runMainLoop).
func init() { runtime.LockOSThread() }

func main() {
	go func() { os.Exit(run(os.Args[1:])) }()
	runMainLoop()
}
