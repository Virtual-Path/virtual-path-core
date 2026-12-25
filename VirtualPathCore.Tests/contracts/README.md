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

`ScenarioV1InteropTests` parses these fixtures, maps them onto the plant hierarchy, resolves every
`modelId` against the starter equipment library (`Resources/Equipment/equipment-library.json`), and
verifies that parsing → serializing preserves the documents. When the contracts change in
`virtual-path-sim`, refresh these three copies from `contracts/examples` (byte-for-byte) in the same PR.
