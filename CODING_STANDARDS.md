# Coding standards

Judgement calls for review. Mechanical rules (names, banned APIs, file locations) belong in checks, not here.

## Host app API

- Only what a Host app needs is `public` on `BrowserPanel`; everything else is `internal` (`Runtime/AssemblyInfo.cs` shows it to tests and Editor code).
- An API change updates the package `README.md`, `CLAUDE.md` and any ADR it contradicts in the same slice. Code that contradicts an ADR is a finding: fix the code or amend the ADR.
- The package never depends on demo code in `Assets/`. Demo-only behaviour (like `PanelSizeStickDemo`) lives in `Assets/`, behind `UNITY_EDITOR || DEVELOPMENT_BUILD`.

## Tidy up after the change

- Remove what the change made unused: members with no references, single-use forwarders (middle men), stale serialized fields.
- A slice that moves or renames files leaves no old name in code, docs or scripts.

## Tests

- A test that drives a real Chrome waits on observable state (`WaitPumped`), never a fixed sleep, and names the cause when it times out (Chrome start, hover count, click).
- A new behaviour gets a test that goes red first. Say so in the report when it did not.
