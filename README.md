# AgentTodo priority

Compare three implementations of a task priority rule. Start at [Python score](python/agenttodo_priority.py), [Go Score](go/priority.go) or [C# PrioritySubject.Score](csharp/Native/PrioritySubject.cs). Each receives the original JSON bytes so it can detect duplicate fields and invalid integer spellings before scoring.

## Read the calculation

Importance and urgency each range from 0 to 10. Multiply their sum by four. Add two points per overdue day, capped at twenty points. Subtract fifteen when blocked, then clamp the total to 0 through 100.

| Score | Class |
| --- | --- |
| 0–24 | low |
| 25–49 | normal |
| 50–74 | high |
| 75–100 | urgent |

Compare how each language represents invalid input and how its adapter records a result. The bindings target Python 3.10+, Go 1.20+ and .NET 10. This source walkthrough omits the comparison runner, the judge and the evaluation data. It establishes no agreement or conformance result.

## License

[Apache License 2.0](LICENSE) · [Notice](NOTICE.md)
