# Sea Power Performance Analyzer development specification

**Proposed companion mod for Keel · Windows retail player · December 2026**

The Sea Power Performance Analyzer is a proposed companion mod for Keel that records frame times, game-wide memory use, and the time spent in selected mod methods. When a mission stutters, mod authors can inspect the slow frame to see which calls in their code took the most time. They can also check whether memory use keeps rising after each return to the menu and compare captures of the same mission to see whether a code change helped.

Ship a separate BepInEx DLL and Workshop item, maintained alongside Keel. Keel supplies loader facts. The companion owns measurement, review and export. Players who omit it incur no sampling or hook costs. Baseline profiling requires no edits to BepInEx or Anchor Chain mods. The numeric budgets below are proposed acceptance targets.

## What the first release delivers

| Investigation | What the modder can do | Result |
|---|---|---|
| Frame hitch | Freeze the surrounding frames and drill down by thread, plugin and method. | Frame time, calls, elapsed time and coverage gaps. |
| Slow simulation | Compare requested speed, achieved speed and frame pacing through pause, load and resume. | Identify a simulation shortfall even when rendering stays smooth. |
| Expensive plugin | Rank measured mods, inspect coverage and select a whole mod for a repeat run. | Startup cost, calls per frame, inclusive and observed self time, worst call. |
| Growing memory | Compare equivalent load/unload checkpoints and look for steadily increasing component calls. | Growth by memory domain, collection activity and named methods worth investigating. |
| Regression | Compare captures of the same workload and display configuration differences. | Per-run percentiles, hitch counts, memory changes and shareable evidence. |
| Unattended VM run | Start and stop capture with the panel closed. Optionally export periodic summaries. | Identified checkpoints and a final capture the test rig can verify and compare. |

[Milestones 1–4](#performance-analyzer-development-roadmap) deliver these workflows for retail v1. Author scopes and resource gauges follow. Dedicated tools provide engine call trees, GPU-pass analysis and heap reference graphs when deeper evidence is needed. [Performance analyzer development roadmap](#performance-analyzer-development-roadmap)

## Lessons from SPT and RimWorld

Dubs Performance Analyzer separates simulation ticks, updates and UI work. Its method views distinguish frequent work from spikes, and its author-defined selections support repeat investigations. Apply that distinction to Sea Power using elapsed mission time as the workload clock. [Dubs Performance Analyzer guide](https://github.com/Dubwise56/Dubs-Performance-Analyzer/blob/develop/README.md)

SPT ModProfiler times Unity callbacks, Harmony patch bodies and state-machine steps. Its broad ranking helps find an unexpected suspect. Its headless capture, periodic exports, callback-growth indicator and frame-start hook provide precedents for the companion. Preserve its practice of reporting failed probes and when a method entered coverage. Sea Power supplies its own method catalog, thresholds and budgets. [SPT ModProfiler v1.4.0](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md)

## Runtime and integration boundaries

The inspected Windows x64 player uses Unity `6000.0.85f2`, a non-development build with Mono/Boehm, BepInEx `5.4.23.2` and HarmonyX `2.9.0`. Its `Seapower-Scripts.dll` matches Keel's `0.9.3-261116` snapshot (SHA-256 prefix `5e9d1a19fb48`). Key game adapters by scripts SHA-256 and engine capabilities by Unity version and renderer. [Game method history](method-history.md)

Package one `BaseUnityPlugin` in the enabled Workshop folder, with Keel as a required Workshop item. Give the companion its own project, test assembly and package target in this repository. Follow Keel's .NET Standard 2.1 build and reference the installed Unity, BepInEx and HarmonyX assemblies. Keel handles duplicate entries, dependency order and the globe startup gate. Initialize controls in `Awake` and defer discovery until ordinary startup completes. [Build layout](building.md) · [Mod packaging](for-mod-authors.md)

```mermaid
flowchart TB
    K["Keel loader facts"] --> I["Plugin and method identities"]
    H["Harmony registrations"] --> I
    I --> P["Selected managed probes"]
    U["Unity and Windows counters"] --> B["Bounded capture buffers"]
    G["Sea Power mission clock"] --> B
    P --> B
    B --> V["Live views"]
    B --> F["Frozen capture or sealed checkpoint"]
    I --> F
    F --> R["Review and compare"]
    F --> W["Background file writer"]
    W --> E["Local JSON and CSV"]
```

The main thread owns Unity access, discovery, UI and hook changes. Callbacks append numeric records to per-thread buffers. A reducer joins spans to frame intervals using an immutable catalog. A single background writer receives sealed plain data. Publish each record's sequence after its fields are complete. Test reduction and serialization without Unity.

## Keel interoperability

**Available today.** Read `Keel.GetUiState()` on the main thread. Defer controls during startup or while Keel's report owns input. On versions without this API, offer manual arming at the menu. `GetReport()` returns human-readable startup results. `IsRunning(guid)` checks a known entry. `SourceOf(assembly)` identifies a published file behind a compat-pack image when available. The runner accumulates preparation and startup wall time in `StartMs`, including loader work. This covers plugins started before the companion. [Public API](../src/SeaPowerKeel/Keel.cs) · [Runner](../src/SeaPowerKeel/Running/Runner.cs)

**Proposed contract.** Prototype against public APIs, assembly metadata and `Chainloader.PluginInfos`. That registry covers BepInEx entries. Complete Anchor Chain and prepared-image attribution warrants an optional main-thread `Keel.GetDiagnosticsSnapshotV1()` returning detached JSON. Discover the method once by capability. The sole dependency points from analyzer to Keel.

| Snapshot fields | Meaning |
|---|---|
| Schema, loader version, game build/hash, complete flag, revision | One consistent loader view at a point in the process. |
| GUID, name, version, entry kind/type, state, loaded module version ID (MVID) | A module can contain several plugins. Held or skipped entries carry inventory only. |
| Published hash, effective image hash, compat-pack ID | Distinguish the distributed file from the code timed. Omit unknown hashes and absolute paths. |
| `startup_ms` | Loader preparation plus startup. Null when unavailable. |

Snapshot after startup, on rescan and at a known mod-list change. A new revision starts a catalog segment. Assembly-load callbacks only set a dirty flag. A patch can arrive without an assembly load, so record the last scan time. An absent or incompatible contract falls back to BepInEx entries and partial ownership. Keep report text for people and use only public APIs for data. [Plugin model](../src/SeaPowerKeel/Model.cs)

Workshop activation requires Keel. A companion started directly by BepInEx without Keel can offer verified process and Unity counters. Reserve Keel's `BeginActivity` for rare operations. Its crash journal flushes and rate-limits entries. [Keel diagnostic scopes](for-mod-authors.md#errors)

## Frames and simulation

Use monotonic `Stopwatch` ticks internally and export integer microseconds from a session origin plus a UTC anchor. Prefer one main-thread heartbeat at a verified start-of-frame point in the active Unity player loop. Consecutive heartbeats define half-open observed frame intervals `[start, end)`, including waits. A callback that executes before the companion's `Update` can then be placed in its observed player-loop frame. PresentMon provides a separate measurement at presentation.

If the hook is unavailable or another mod replaces the loop, use the companion's `Update` heartbeat. Set `frame_boundary` to `player_loop_start` or `update_fallback` in each segment and show it in hitch details. Only one source advances the frame sequence. On a switch, start a segment, mark the discontinuity and omit the interval spanning the switch from frame statistics. In fallback mode show contributions within the observed interval and flag possible one-frame misalignment. Install and remove the analyzer's node against the current loop, preserving other mods' nodes. [Unity player-loop API](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/LowLevel.PlayerLoop.GetCurrentPlayerLoop.html) · [SPT frame attribution](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md#limits-important-for-interpretation)

| Signal | Collection and interpretation |
|---|---|
| Frame pacing | Record median, p95, p99, maximum and count above budget, with the number of valid intervals. Use nearest rank, index `ceil(p × N)` starting at one. A 60 FPS budget is about 16.67 ms. |
| Main thread, render thread, GPU | Enumerate `ProfilerRecorderHandle.GetAvailable` and validate units. Direct `FrameTimingManager` capture depends on player settings. A recorder can activate individual timing counters on demand. Join delayed GPU timings only with a validated frame ID or timestamp. Otherwise show a separate series. |
| Rendering workload | Collect supported draw calls, batches or triangles per frame. CPU submission and GPU execution can overlap. These counters describe the whole scene. |
| Simulation | The matched assembly exposes static `SeaPower.GameTime` getters `missionElapsedTime` (double) and `TimeCompression` (float). Bind verified signatures once. Check time units and compare compression with the UI at pause, 1× and accelerated speed before labeling it requested speed. Achieved speed is the change in mission seconds divided by real seconds across uninterrupted play. |
| Mission context | Record menu, load, play, pause, unload and return where verified events exist. Always offer manual markers. Add unit count only from a cheap, validated source. Clock resets and scene changes start new segments. |

An unmatched scripts hash disables its game adapter. Keep the heartbeat and verified counters active. Store source, units, cadence and reason for missing data. Preserve valid zeros, and flag provider sentinel values such as an unavailable GPU duration. [Release counter availability](https://docs.unity.com/en-us/engine/6000.0/manual/analysis/profiler/counters-reference) · [Frame timing](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/FrameTimingManager.html)

## Timing mod code and assigning ownership

At a safe point, enumerate known plugin modules, concrete `Update`, `FixedUpdate`, `LateUpdate` and `OnGUI` methods, and Harmony's registered targets and patch bodies. An Anchor Chain entry can contribute patches without creating a `MonoBehaviour`. Offer identified coroutine or async `MoveNext` bodies individually. Record each step on its executing thread. Link suspended intervals only through an explicit operation ID.

Key methods by effective module MVID and metadata token. Store declaring type and full signature. Deduplicate the same entry reported by Keel and BepInEx, retaining aliases for a dual-entry mod. An exact entry type or a patch owner GUID corroborated by its module gives direct ownership. A module containing one plugin supports assembly-level attribution. Shared helpers, multiple plausible plugins or generated methods with insufficient identity retain candidate names or `unknown`. The call tree preserves the parent and the callee's separate owner. [Keel owner lookup](../src/SeaPowerKeel/Running/Runner.cs)

Install selected probes under a dedicated Harmony ID. Use a timing prefix and a guarded finalizer that closes the span once on return or exception. Preserve return values, exception identity, skipped originals and ordering of existing patches. Bracketing a mod's prefix or postfix measures that body. Bracketing a game target includes the original and its patch chain. List transpilers as contributors. Their emitted work executes inside the rewritten target. [Harmony transpilers](https://harmony.pardeike.net/articles/patching-transpiler.html)

Keep a bounded invocation stack per thread. At exit, inclusive time is elapsed wall time. **Observed self time** subtracts directly measured children's inclusive time. Unmeasured callees and waits remain. An 8 ms callback containing a measured 3 ms helper contributes 5 ms and 3 ms to a non-overlapping breakdown. Adding inclusive rows would report 11 ms. Clip spans to the displayed interval, count calls by entry time and keep worker lanes separate.

Expose `selected`, `installed`, `observed`, `skipped` and `failed` with reasons. Inlining can bypass an installed hook. A body registered on multiple targets gets one row listing possible targets. Late registrations enter at rescan. Divide calls by complete covered frames, including zero-call frames. Skip open generics or incompatible hooks. On missing exits or parents, mark a gap and withhold affected self-time rankings.

### Finding a suspect within the 256-probe budget

Discover eligible bodies before installing timers. For each mod, show counts of distinct **eligible**, **instrumented** and **observed** methods together in the live ranking and export. Eligible means the body passed discovery checks. If discovery hits its catalog limit, label the count as a lower bound. Instrumented means its probe installed successfully. Observed means it produced a call in the displayed window. Keep budget exclusions, installation failures and installed probes with no calls distinguishable. Deduplicate bodies registered on several targets. Shared or unresolved ownership gets its own row.

Offer a broad first pass when the user has no suspect. Take one method per mod in rounds, sorting by GUID and using a stable method order within each mod. Keep ambiguous bodies in a shared or unknown group. Rank the measured main-thread work by observed self time per covered frame. Allow sorting by calls or worst frame, and show time on worker threads separately. Leave uninstrumented mods visible with empty timing cells. Selecting a row reveals the contributing methods, their coverage and a **Profile this mod next run** action.

Preview the selection before the next arm. Save the GUID, effective module identity and selected method keys in a preset the next process can load. If the module changes, show the selection differences before comparing results. If the whole mod fits, time all its eligible bodies. If it exceeds the global cap, offer category filters or reproducible batches with their method lists saved in the manifest. For example, 300 eligible methods with the full budget available take runs of 256 and 44. Use the same mission in each run. Display each run's frame totals independently because the two batches measured different frames. A rescan that changes the selection starts a new coverage segment.

## Memory trends and leak investigation

At 1 Hz sample Windows private bytes (private committed memory) and working set (resident pages). Read `GC Used Memory`, `GC Reserved Memory`, Unity allocator totals and available graphics/audio counters on the main thread. Report each domain separately because they overlap. Changes in `GC.CollectionCount(0)` on this collector indicate collection frequency. Pause duration requires a timed event source. [Windows private bytes](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/using-performance-monitor-to-find-a-user-mode-memory-leak)

Release Unity omits `GC Allocated In Frame`. Unity 6's Boehm backend returns zero for the current-thread allocation counter. Qualify any future allocation provider with a known allocation and a no-allocation control on the measured thread. Whole-heap deltas include concurrent work, collection and reuse. Export them as heap changes. A native allocation-event collector would require a separate opt-in and overhead test. [Unity's Boehm implementation](https://raw.githubusercontent.com/Unity-Technologies/mono/unity-6000.0-mbe/mono/metadata/boehm-gc.c)

Warm the menu and mission once. Sample the same checkpoint after each load, close and return, allowing the same settling time. Record natural collections, used and reserved heap, process memory and any gauge for the suspected resource. Keep forced collections and snapshots in dedicated diagnostic runs. Repeated growth after equivalent work is a reason to inspect survivors.

![Synthetic post-unload heap use over five cycles. Baseline rises from 160 to 163 MiB. Adding the test mod raises the ending value to 201 MiB.](pictures/performance-analyzer-memory.png)

*Illustrative data at ten seconds after each return. At cycle five the test run has grown 38 MiB more than the baseline. A panel subscription count or a reference path can distinguish retained panels from a cache filling up.*

Unity gates native snapshot capture on profiler support. With a matching development player, compare Memory Profiler snapshots and follow incoming references to survivors. Retail gauges can count resources at register/unregister boundaries. Use counts or bounded weak references so tracking allows collection. [Unity leak investigation](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/find-memory-leaks.html) · [Development-player profiling](https://docs.unity.com/en-us/engine/6000.0/manual/analysis/profiler/profiling-applications/profiling-target-device)

### Sustained growth in component callbacks

Flag a measured `Update` or `LateUpdate` whose calls per complete frame keep climbing under comparable conditions. For `FixedUpdate`, divide by verified physics steps in the same window. With an unavailable step count, leave that rate unavailable. This normalization matters when time compression changes how many physics steps fit in a rendered frame.

An initial rule for calibration on the rig is four consecutive 30-second windows with rising rates and a net gain of at least one call per frame or step. Compare windows only while mission phase, speed and probe coverage stay stable. Restart the series after a change or a data gap, including a window with no verified frames or steps. Clear the live flag when the rate returns to its starting level. Export the method, owner, starting and latest rates, denominator, duration and relevant timestamps. Keep the historical marker for review.

More active units can legitimately cause more callbacks. Use the flag to pick a method to inspect. Across reloads, compare matching post-unload checkpoints and look for corroborating object counts, heap growth or a retaining reference. [SPT growth indicator](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md#usage)

## Capture controls and failure behavior

Give the panel a configurable shortcut distinct from Keel's Ctrl+Shift+K. **Arm** starts global metrics. **Detail** adds selected probes after calibration. **Mark** adds a bookmark. **Freeze** retains history and a short tail. **Review** exposes the frame table, thread lanes, plugin/method tree and memory checkpoints. Closing the UI leaves capture active. Keep the capture indicator visible and record panel visibility.

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Armed: Arm
    Armed --> Armed: Periodic checkpoint or continuous-mode hitch
    Armed --> Tail: Manual freeze or freeze-on-hitch
    Tail --> Frozen: Tail elapsed or stop
    Armed --> Frozen: Stop now
    Frozen --> Writing: Export
    Writing --> Frozen: Saved or retryable error
    Frozen --> Idle: Discard or finish
    Armed --> Idle: Cancel
```

Start idle. While armed, keep 10 seconds of frame history plus a 2-second tail, capped at 4,096 frame records. Default hitch trigger is one interval ≥50 ms. Additional triggers during the tail add markers. Stop freezes immediately. Retain up to 7,200 one-second memory samples per armed period. Keep 120 one-minute summaries of frame count, summed frame time, maximum, hitch count and memory range for long missions. Compute exact percentiles from retained raw frames. Calibrate with matched batches of empty fixture calls before and after instrumentation. Export the per-call timing floor and flag measurements near it. Detail coverage starts at installation. A short prehistory or overwritten interval is marked in the capture.

Preallocate a global 16 MiB detail-record pool, at most 256 selected bodies and 64 measured stack levels per thread. Reserve at most 32 thread slots. Keep one active or frozen event pool, shared read-only with the writer. Bound catalog entries. Count rolled-off history separately from capacity drops. Under load, shed detail before frame and memory samples. Refresh the UI at most four times a second. Keep formatted strings, reflection, file I/O and contended locks off the callback path. Mark scan, calibration and export intervals as analyzer activity.

On stop, reject new entries, drain in-flight calls and mark timed-out spans truncated. Then seal the generation for export and discard late exits for it. Retire only the analyzer's own hooks and dispose its recorders. Segment a scene change, and unsubscribe handlers on plugin unload. Disable only the failing hook or counter. Preserve frozen data after disk errors. The observer must preserve mod exceptions and Keel's plugin state.

### Headless capture and periodic exports

The test rig should drive the same recorder with the game rendering normally and the analyzer panel closed. Each game process starts idle. When local control is enabled, publish a fresh session ID in `BepInEx/PerformanceAnalyzer/Control/`. The rig submits one start, mark or stop request at a time by atomic rename. Each request carries the session ID and an increasing sequence number. Start names a preset. Its acknowledgement supplies the capture ID and lists coverage and failures once initialization is complete. The rig waits for readiness before starting the workload and includes the capture ID on mark and stop. Replay the last acknowledgement for a duplicate request and reject stale sequences or sessions. Poll commands outside timed callbacks.

Allow the rig to choose the usual freeze-on-hitch behavior or a continuous run. In continuous mode a hitch adds a marker and capture continues until stop. In either mode, keep the interval's top measured main-thread contributors and each contributor's costliest measured method by observed self time, with coverage and boundary source. Leave an unexplained hitch visible when no measured method accounts for it. Show collection activity at the resolution of its provider. A 1 Hz collection-count change can mark the corresponding sample interval. Assigning it to one frame requires frame-level evidence.

Periodic export is opt-in and uses measured time. At a configured interval, seal a bounded summary for the background writer while frame and memory sampling continue. Keep the detailed event pool with the active recorder. If the writer is busy, count the skipped checkpoint. Set a checkpoint limit per capture. When it is reached, report it, preserve the files already written and continue sampling until stop. Stop freezes the retained history and requests a final export. Report completion and the final path only after successful publication. On failure return the error. A new stop request for that frozen capture retries the export. [SPT unattended capture](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md#headless-capture)

## Capture format and external tools

Write the final capture under `BepInEx/PerformanceAnalyzer/Captures/<session-id>/<capture-id>/`. Put periodic summaries beside it under `<capture-id>.checkpoints/<sequence>/` in the same session directory. For each export, build a sibling `.partial` directory, close its streams and rename on the same volume. Readers list only completed directories. Retry under a fresh temporary name. Record the schema major/minor, clock frequency, session origin and capture mode. Readers tolerate additive fields and explain incompatible major versions.

Label each export `checkpoint` or `final` with its session and capture IDs, covered interval, segment and coverage IDs, and number of skipped checkpoints. A checkpoint has an increasing sequence number and bounded cumulative summaries for the current segment. Subtract additive totals only between checkpoints with matching segment and coverage IDs. Maxima and percentiles describe their own windows. The final export includes the retained frames and detailed spans. After an interruption the rig can recover the latest completed checkpoint and identify the missing tail.

| File | Minimum contents |
|---|---|
| `manifest.json` | IDs, export kind and interval, versions/hashes, renderer and hardware class, resolution, cap/VSync, scenario label, mod inventory and optional digest of mod settings. Record each segment’s frame boundary, the preset and method keys for each batch, per-mod coverage counts, thread keys, units, sources, trigger, timing calibration, drops and completion reason. |
| `frames.csv` | Segment, frame ID, `start_us`, `end_us`, optional main/render/GPU durations, mission seconds, requested speed, unit count and quality flags. |
| `memory.csv` | Timestamp, private/resident bytes, managed used/reserved bytes, collection count and optional gauges. |
| `trends.csv` | Segment, bucket start/end, frame count, summed and worst interval, hitch count and memory range. Split buckets at segment changes. |
| `spans.csv` | Invocation, parent, thread and method keys, start/end times and completion status within the detail window. |
| `methods.csv` and `markers.csv` | Calls, inclusive and observed self totals, worst call, covered frames, installation status and observation window. Markers include phase, speed, coverage changes, bookmarks, hitches and their measured contributors, and callback-growth flags with the rates and denominators that triggered them. |

Use UTF-8, invariant decimals and standard CSV quoting. Empty numeric fields carry a missing reason in the row or capability map. This synthetic excerpt shows a 53 ms interval. Join spans by segment and timestamp.

```csv
segment,frame_id,start_us,end_us,gpu_us,flags
2,841,12000000,12053000,,gpu_unavailable
```

Keep manual and headless exports local. Use an editable scenario label and module identities. Omit usernames, absolute paths, save contents and raw logs. Escape control characters and neutralize spreadsheet formula prefixes in CSV text fields. A shareable summary includes the mod set, capture differences and coverage.

PresentMon measures presentation pacing and supported GPU-busy time. Correlate by process and a verified common clock anchor, or compare marked intervals and state alignment uncertainty. dotTrace provides a Unity/Mono timeline and sampled stacks. BepInEx.Debug's Simple Mono Profiler offers instrumented call counts at higher overhead. Use separate matched runs for each tool. [PresentMon metrics](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) · [dotTrace](https://www.jetbrains.com/help/profiler/Profile_Unity_Application.html) · [Simple Mono Profiler](https://github.com/BepInEx/BepInEx.Debug#simple-mono-profiler)

## Comparison and acceptance

Use fresh processes for each run. Keel's live disable can remove registered patches and destroy a plugin component, while loaded assemblies, subscriptions or created objects can survive. For a **mod comparison**, keep the analyzer mode, probe set on common code, required dependencies, save, camera route, graphics settings and requested simulation speed fixed. For an **overhead comparison**, hold the mod set fixed and vary the analyzer between absent, installed idle, armed and detail. Warm up first and alternate run order. Compare equal-duration playing intervals and identical post-unload checkpoints. [Keel's live-disable behavior](../src/SeaPowerKeel/Running/Runner.cs)

For example, a mod can create icons in a short callback and leave Unity drawing them for minutes. Report the callback time, draw-count change and repeatable frame-time delta as three separate observations.

Show per-run p95/p99 and hitch counts with both absolute and percentage changes. Leave percentages blank for a zero baseline. Show spreads across at least three paired runs and flag a change smaller than run-to-run variation as inconclusive. Compare exact method keys within matching binaries. Across mod versions, match on GUID and full signature only when unique and label that match. A changed game hash, renderer, phase or coverage is visible before interpreting differences.

| Acceptance check | Evidence required |
|---|---|
| Accounting, offline | Fake-clock fixtures for an 8 ms parent with a 3 ms child, recursion, exceptions, a call crossing a frame, two concurrent threads and a dropped event. Verify counts, 5 ms observed self time for the parent, independent thread lanes and missing-data flags. |
| Integration, VM | Run BepInEx and Anchor Chain fixtures, two plugins in one DLL, two patches on one target, a late patch, a transpiler and a coroutine that yields. Check ownership, skipped originals, results and exceptions before/during/after capture. Confirm Keel report input, older API fallback and idempotent teardown. |
| Accuracy and leaks, VM | Exercise pause, acceleration, mission reload and the same menu checkpoint five times. Contrast a transient allocator, a bounded pool and deliberately retained fixture objects. Check collection and GPU capability behavior. No unavailable counter may pass the test as zero. |
| Overhead, VM | Take 120-second PresentMon traces after warm-up on an uncapped, CPU-limited reference VM workload. Proposed global-mode limit is a median paired p95 frame-time increase of 0.5 ms, and 1.0 ms for a detail preset of 32 methods at 1,000 total calls/frame. Report p99, actual calls and the empty-probe cost alongside results. Revisit the preset if the budget fails. |
| Bounded operation and export | Run beyond both ring capacities, try overlapping exports and a denied write, retry, then reopen a completed capture offline. Verify bounded storage, dropped counts, schema compatibility, quoted text and preservation of previous exports. |
| Automated capture, VM | With the panel closed, start, mark, trigger a hitch and stop. Delay a write, resend a request and interrupt a separate run during export. Verify the capture ID, readiness, ongoing frame sampling, counted skips, the last published directory and the final acknowledgement. |
| Frame and callback attribution, VM | Place a known expensive callback before the companion's `Update`, replace the active player loop and exercise both heartbeat sources. Check segment flags and hitch contributors. Increase and then release fixture components. Vary the number of physics steps per frame with a fixed component count and verify the growth indicator. |

## Performance analyzer development roadmap

This is the proposed delivery sequence for the companion. Milestones 1–4 make up the first Windows retail release. Each milestone ends with evidence a maintainer can reproduce. Unattended recording comes early so the same VM workload can qualify per-mod timing, memory signals and later releases. The loader has its own roadmap. [Keel community roadmap](community/ROADMAP.md)

### Milestone 1 · Capture a trustworthy retail baseline

Package the companion as a separate BepInEx plugin. Deliver the capability report, frame and memory histories, mission clock on recognized builds, manual markers, freeze/review and local export. Prefer a verified start-of-frame player-loop hook and label the `Update` fallback in captures.

**Ready when** a tester can warm one mission, mark pause, 1× and accelerated play, return to the menu and reopen the capture offline. Use a fixture with work on both sides of the companion's `Update`. Check its frame assignment against the player-loop markers and compare presentation pacing with PresentMon. Replace the loop during capture and verify the switch yields one frame sequence, a marked gap and a visible fallback label. An unmatched scripts hash must still give usable generic counters.

### Milestone 2 · Run repeatable captures without opening the panel

Deliver local start, mark and stop commands, readiness reporting, continuous recording and optional periodic summary exports. Give the VM runner a reproducible way to select a preset, wait for capture, exercise a mission and collect the correct files even if a previous run was interrupted.

**Ready when** the runner completes a marked mission without UI input to the analyzer. Demonstrate that a hitch leaves continuous recording active, a slow checkpoint writer leaves frame sampling active, and a repeated stop yields the same final result. Interrupt a second run during a write and reopen its last completed checkpoint. Start a new process and verify an old command cannot arm or stop it.

### Milestone 3 · Find a costly mod and trace its methods

Deliver the mod ranking, method drill-down, per-thread timing, hitch contributors and visible ownership confidence. Show eligible, instrumented and observed counts for each mod. Start with a broad, capped pass, then let the modder select **Profile this mod next run**. Save repeatable batches when a selected mod exceeds the 256-body budget. Use Keel's public loader facts first. If the fixture exposes missing Anchor Chain or prepared-image identity, submit the optional diagnostics snapshot through Keel's `#proposals` process. The companion can ship partial ownership with the gap labeled. [Community proposals](community/how-we-work.md)

**Ready when** a tester starting without a suspect can find an intentionally expensive callback in the ranked list, select its mod, then identify the method in the hitch interval on a fresh run. Verify nested self time and separate worker lanes. Include a shared DLL, a body registered on multiple targets, a failed probe and a never-called body. A 300-method fixture must yield reproducible batches of 256 and 44 with the full budget available, and each capture must identify its measured subset.

### Milestone 4 · Qualify memory investigations and release v1

Deliver the sustained callback-growth indicator, repeatable post-unload checkpoints and side-by-side regression reports. Preserve the triggering method, owner and calls per frame or physics step so an author can reproduce the warning. Show process, managed heap and verified Unity memory counters alongside the marked workload. These readings can guide a separate investigation of which objects survived.

**Ready to release when** a growing-component fixture trips the indicator, a fixed component count at changing physics speed stays clear, and a single-window spike followed by recovery produces no sustained warning. Check a bounded pool and deliberately retained objects at equivalent post-unload checkpoints. Use paired fresh processes to qualify overhead and the frame, memory and export checks. Publish the supported game hashes, available counters, measured overhead and known coverage gaps with the separate Workshop item. [Comparison and acceptance](#comparison-and-acceptance) · [Release procedure](community/releases.md)

### Development after v1

| Area | Candidate and evidence needed |
|---|---|
| Author instrumentation | Add optional pre-registered scopes, async operation IDs and numeric resource gauges when a real mod needs to trace deferred work or explain a surviving resource. Prototype a GUID-bound `RebuildMapPanel` scope and an `ActivePanelSubscriptions` gauge. Verify that queue wait and execution on different threads remain distinct, gauge tracking permits collection, and the mod runs with a no-op provider when the companion is absent. |
| Targeted Sea Power methods | Use repeatable hitches with little measured mod time to choose a small preset of base-game methods, following SPT's use of curated game probes. Verify method identity and behavior on each supported scripts hash, publish the preset's coverage and measure its overhead before enabling it. [SPT game profiling](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md) |
| Additional providers and platforms | Qualify any opt-in allocation-event provider with a known allocation, a no-allocation control and an overhead measurement. Publish separate capability and cost results before advertising Linux/Proton or development-player support. |

For every supported game, Unity, BepInEx, HarmonyX or Keel update, run the offline fixtures first and qualify the changed integrations in the test VM. Recheck the game hash and method signatures, player-loop ownership and fallback, counter availability, mod attribution and a fresh headless export. Repeat overhead measurements when hooks or the runtime change. Keep verified generic metrics available while affected adapters are requalified, record the results in the release's support matrix, and use reproducible modder captures to prioritize the next methods and counters. [Keel test procedure](how-to-test.md)
