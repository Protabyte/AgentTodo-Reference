// Package priority implements the provisional agenttodo.priority draft.2 native Go binding.
package priority

import (
	"bytes"
	"encoding/json"
	"errors"
	"io"
	"unicode/utf8"
)

// ErrInvalidInput is the stable invalid-input category. Only this sentinel
// identifies that category in the native Go binding.
var ErrInvalidInput = errors.New("invalid-input")

// Score receives the original text bytes, without mutating them. A normal
// return is map[string]any{"score": int, "class": string}, with a nil error.
// Invalid input returns nil and ErrInvalidInput.
func Score(input []byte) (any, error) {
	if !utf8.Valid(input) {
		return nil, ErrInvalidInput
	}
	d := json.NewDecoder(bytes.NewReader(input))
	d.UseNumber()
	first, err := d.Token()
	if err != nil || first != json.Delim('{') {
		return nil, ErrInvalidInput
	}

	var importance, urgency, overdueDays int
	var blocked bool
	seen := make(map[string]bool, 4)
	for d.More() {
		keyToken, err := d.Token()
		key, ok := keyToken.(string)
		if err != nil || !ok || seen[key] {
			return nil, ErrInvalidInput
		}
		seen[key] = true

		value, err := d.Token()
		if err != nil {
			return nil, ErrInvalidInput
		}
		switch key {
		case "importance":
			importance, ok = plainInteger(value, 10)
		case "urgency":
			urgency, ok = plainInteger(value, 10)
		case "overdueDays":
			overdueDays, ok = plainInteger(value, 36500)
		case "blocked":
			blocked, ok = value.(bool)
		default:
			return nil, ErrInvalidInput
		}
		if !ok {
			return nil, ErrInvalidInput
		}
	}
	end, err := d.Token()
	if err != nil || end != json.Delim('}') || len(seen) != 4 {
		return nil, ErrInvalidInput
	}
	if _, err := d.Token(); err != io.EOF {
		return nil, ErrInvalidInput
	}

	overdueContribution := 2 * overdueDays
	if overdueContribution > 20 {
		overdueContribution = 20
	}
	score := 4*importance + 4*urgency + overdueContribution
	if blocked {
		score -= 15
	}
	if score < 0 {
		score = 0
	}
	if score > 100 {
		score = 100
	}

	var class string
	switch {
	case score <= 24:
		class = "low"
	case score <= 49:
		class = "normal"
	case score <= 74:
		class = "high"
	default:
		class = "urgent"
	}
	return map[string]any{"score": score, "class": class}, nil
}

// The range is checked after each digit, before a further multiplication.
// Thus even an arbitrarily long token never overflows the native integer.
func plainInteger(value any, max int) (int, bool) {
	number, ok := value.(json.Number)
	if !ok {
		return 0, false
	}
	s := string(number)
	if len(s) == 0 || (len(s) > 1 && s[0] == '0') {
		return 0, false
	}
	n := 0
	for i := 0; i < len(s); i++ {
		if s[i] < '0' || s[i] > '9' {
			return 0, false
		}
		n = 10*n + int(s[i]-'0')
		if n > max {
			return 0, false
		}
	}
	return n, true
}
