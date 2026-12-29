// Package adapter implements fixture handover and records native observations.
// It never judges a case and does not read case expectations.
package adapter

import (
	"bytes"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"strings"

	priority "example.invalid/agenttodo/nativego"
)

// Subject is the native interface. The binding's real function or an
// independently supplied function with this signature can be injected.
type Subject func([]byte) (any, error)

// Run reads and verifies the fixture, makes exactly one subject call with
// those bytes on successful verification, and writes the observed return.
// Errors from Run itself concern fixture handover or recording, not a verdict.
// A subject panic or process exit is intentionally not intercepted.
func Run(fixturePath, expectedSHA256 string, subject Subject, out io.Writer) error {
	expected, err := hex.DecodeString(strings.TrimPrefix(expectedSHA256, "sha256:"))
	if err != nil || len(expected) != sha256.Size {
		return fmt.Errorf("expected SHA-256 must be a 64-digit hexadecimal digest, optionally prefixed sha256:")
	}
	input, err := os.ReadFile(fixturePath)
	if err != nil {
		return fmt.Errorf("read fixture: %w", err)
	}
	actual := sha256.Sum256(input)
	if !bytes.Equal(actual[:], expected) {
		return fmt.Errorf("fixture SHA-256 mismatch: got sha256:%x", actual)
	}

	result, subjectErr := subject(input)
	return json.NewEncoder(out).Encode(observation(result, subjectErr))
}

// Observation recognizes only the declared native return shapes, without
// validating score bounds, class membership, or their relation to the input.
// It does not discard a result returned together with an error.
func observation(result any, err error) any {
	if err == priority.ErrInvalidInput && result == nil {
		return map[string]any{"failure": "invalid-input"}
	}
	if err == nil && normalShape(result) {
		return map[string]any{"result": result}
	}

	// Unexpected observations are deliberately outside $defs.observation.
	// Preserve the returned value, its native type, and any concurrent error.
	// In particular float64(20) is not silently recorded as an integer score.
	record := map[string]any{"nativeReturn": describe(result)}
	if err != nil {
		record["nativeError"] = map[string]any{
			"goType":           fmt.Sprintf("%T", err),
			"goRepresentation": fmt.Sprintf("%#v", err),
			"message":          err.Error(),
			"isInvalidInput":   err == priority.ErrInvalidInput,
		}
	}
	return record
}

func normalShape(result any) bool {
	m, ok := result.(map[string]any)
	if !ok || len(m) != 2 {
		return false
	}
	_, scoreOK := m["score"].(int)
	_, classOK := m["class"].(string)
	return scoreOK && classOK
}

type nativeValue struct {
	GoType           string            `json:"goType"`
	GoRepresentation string            `json:"goRepresentation"`
	JSON             json.RawMessage   `json:"json,omitempty"`
	JSONError        string            `json:"jsonError,omitempty"`
	MemberTypes      map[string]string `json:"memberTypes,omitempty"`
}

// describe uses the standard Go representation and type information for
// unexpected native returns. JSON serialization is supplemental and may
// be unavailable; it is not substituted for the native representation.
func describe(value any) nativeValue {
	n := nativeValue{
		GoType:           fmt.Sprintf("%T", value),
		GoRepresentation: fmt.Sprintf("%#v", value),
	}
	if b, err := json.Marshal(value); err == nil {
		n.JSON = b
	} else {
		n.JSONError = err.Error()
	}
	if m, ok := value.(map[string]any); ok {
		n.MemberTypes = make(map[string]string, len(m))
		for key, member := range m {
			n.MemberTypes[key] = fmt.Sprintf("%T", member)
		}
	}
	return n
}
