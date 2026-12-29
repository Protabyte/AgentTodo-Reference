// agenttodo-observe records one fixture observation. It is not a judge.
package main

import (
	"fmt"
	"os"

	priority "example.invalid/agenttodo/nativego"
	"example.invalid/agenttodo/nativego/adapter"
)

func main() {
	if len(os.Args) != 3 {
		fmt.Fprintln(os.Stderr, "usage: agenttodo-observe FIXTURE EXPECTED_SHA256")
		os.Exit(2)
	}

	if err := adapter.Run(os.Args[1], os.Args[2], priority.Score, os.Stdout); err != nil {
		fmt.Fprintln(os.Stderr, err)
		os.Exit(2)
	}
}
