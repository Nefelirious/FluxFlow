// Command pack makes FluxFlow-Mac-<version>.zip from the built program and the files in ../package.
// It sets the "may run" permission inside the zip itself, so the zip works on a Mac even when it was made
// on Windows (zips made by Windows lose that permission). Run from the mac folder: go run ./tools/pack V1
package main

import (
	"archive/zip"
	"bytes"
	"fmt"
	"os"
	"path/filepath"
	"strings"
	"time"
)

func main() {
	version := "V1"
	if len(os.Args) > 1 {
		version = os.Args[1]
	}
	out := "FluxFlow-Mac-" + version + ".zip"
	files := []struct {
		src, name string
		mode      os.FileMode
	}{
		{filepath.Join("build", "fluxflow"), "fluxflow", 0o755},
		{filepath.Join("package", "Start FluxFlow.command"), "Start FluxFlow.command", 0o755},
		{filepath.Join("package", "README.txt"), "README.txt", 0o644},
	}
	f, err := os.Create(out)
	if err != nil {
		fail(err)
	}
	zw := zip.NewWriter(f)
	for _, file := range files {
		data, err := os.ReadFile(file.src)
		if err != nil {
			fail(err)
		}
		if strings.HasSuffix(file.name, ".command") {
			// A script saved on Windows may have Windows line endings, which a Mac can't run.
			data = bytes.ReplaceAll(data, []byte("\r\n"), []byte("\n"))
		}
		h := &zip.FileHeader{Name: "FluxFlow-Mac/" + file.name, Method: zip.Deflate, Modified: time.Now()}
		h.SetMode(file.mode)
		w, err := zw.CreateHeader(h)
		if err != nil {
			fail(err)
		}
		if _, err := w.Write(data); err != nil {
			fail(err)
		}
	}
	if err := zw.Close(); err != nil {
		fail(err)
	}
	f.Close()
	fmt.Println("Made", out)
}

func fail(err error) {
	fmt.Println("pack:", err)
	os.Exit(1)
}
