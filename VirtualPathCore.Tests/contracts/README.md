# Contract test fixtures

The Scenario v1 example files in this folder are **copies** of the fixtures from the sibling
`virtual-path-sim` repository, which remains the single source of truth. They are stored here so
`virtual-path-core` builds standalone, and `VirtualPathCore.Tests.csproj` copies them to the test
output under `contracts/`:

| File (and test output path) | Source (single source of truth) |
| --- | --- |
| `scenario-inspection-line.json` | `virtual-path-sim/contracts/examples/scenario-inspection-line.json` |
| `scenario-palletizing.json` | `virtual-path-sim/contracts/examples/scenario-palletizing.json` |
| `scenario-machining.json` | `virtual-path-sim/contracts/examples/scenario-machining.json` |
| `sim-events.ndjson` | `virtual-path-sim/contracts/examples/sim-events.ndjson` |
| `sim-run-machining.json` | authored here (not a sim repo fixture): a realistic `SimRunRecord` (`run.json`) for `scn_machining_cell` with two seeds, per-station KPIs, bottleneck rankings, aggregate KPIs and event log refs, matching the field names of `com.virtualpath.sim.run.SimRunRecord` / `KpiAggregate` / `StationAggregate` / `SimKpi` / `StationKpi` |

`ScenarioV1InteropTests` parses these fixtures, maps them onto the plant hierarchy, resolves every
`modelId` against the starter equipment library (`Resources/Equipment/equipment-library.json`), and
verifies that parsing → serializing preserves the documents. When the contracts change in
`virtual-path-sim`, refresh these three copies from `contracts/examples` (byte-for-byte) in the same PR.
`PlaybackEventLogTests` and `SimRunRecordJsonTests` consume `sim-events.ndjson` and `sim-run-machining.json`
for the M3 playback pipeline. The fixture values are internally consistent (state fractions sum to 1,
`utilization = processingFraction + setupFraction`, `oee = availability × performance × quality`,
aggregate = mean of the two seeds).
