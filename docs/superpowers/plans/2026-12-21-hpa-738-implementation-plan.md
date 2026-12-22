# [HPA-738] Implementation Plan: Make the playing-sound test fixture independent of wall-clock time

**Design spec:** [docs/superpowers/specs/2026-12-21-hpa-738-design.md](../specs/2026-12-21-hpa-738-design.md)
**Linear issue:** [HPA-738](https://linear.app/cwchanap/issue/HPA-738/test-fix-timing-flake-in-gameplayaudiosession-stopall-audio-instance)
**Branch / PR:** `jack65786656/hpa-738-test-fix-timing-flake-in` (single PR)

One helper edit and one new test file, all in `DTXMania.Test`. No production code changes.

## 1. Add the failing regression test

- [ ] Create `DTXMania.Test/Helpers/PlayingSoundInstanceTests.cs`:

  ```csharp
  using System.Threading;
  using Microsoft.Xna.Framework.Audio;
  using Xunit;

  namespace DTXMania.Test.Helpers
  {
      [Trait("Category", "Unit")]
      public class PlayingSoundInstanceTests
      {
          [AudioFact]
          public void Create_WhenTestStallsPastBufferLength_ShouldStillBePlaying()
          {
              using var playing = PlayingSoundInstance.Create();

              // Longer than the one-second buffer; extra delay cannot fail this.
              Thread.Sleep(1200);

              Assert.Equal(SoundState.Playing, playing.Instance.State);
          }
      }
  }
  ```

- [ ] Run it and confirm it fails with `Expected: Playing`, `Actual: Stopped`:

  ```sh
  ALSOFT_DRIVERS=null dotnet test DTXMania.Test/DTXMania.Test.csproj \
    --filter "FullyQualifiedName~PlayingSoundInstanceTests"
  ```

## 2. Fix the fixture

All edits are in `DTXMania.Test/Helpers/AudioTestAttributes.cs`.

- [ ] In `PlayingSoundInstance.Create()`, loop the instance before playing it:

  ```csharp
  var instance = effect.CreateInstance();
  instance.IsLooped = true;
  instance.Play();
  ```

- [ ] Replace the comment on `s_silencePcm`:

  ```csharp
  // One second of mono PCM16 silence: a real source needs a real buffer.
  // Create() loops it, so playback never ends on its own during a slow test.
  ```

- [ ] Replace the body of the `try` block in `AudioTestGate.ProbeAvailability()`:

  ```csharp
  using var playing = PlayingSoundInstance.Create();
  return true;
  ```

- [ ] Change `CreateEffect()` from `internal` to `private`.
- [ ] Rerun the test from step 1 and confirm it passes.

## 3. Commit

- [ ] `fix: loop silent test audio so stalls cannot end it (HPA-738)`

## E2E Acceptance Criteria

Every check is automated and run by the agent. This ticket changes test code only, so the game MCP tools have nothing to exercise and no screenshot check applies. The end-to-end flow here is the unit suite in CI, read through the GitHub MCP tools or `gh`.

- [ ] **Regression test:** `Create_WhenTestStallsPastBufferLength_ShouldStillBePlaying` fails before step 2 and passes after it.
- [ ] **Repeated macOS runs, as the ticket asks:** build once, then run the new test and the three affected tests 20 times. Expect 20 lines, each with `Failed: 0`, `Passed: 4`, `Skipped: 0`:

  ```sh
  export ALSOFT_DRIVERS=null
  dotnet build DTXMania.Test/DTXMania.Test.csproj
  lane() {
    for i in 1 2 3 4 5; do
      dotnet test DTXMania.Test/DTXMania.Test.csproj --no-build \
        --filter "FullyQualifiedName~PlayingSoundInstanceTests|FullyQualifiedName~ShouldStopLiveBgmAndChip" \
        | grep -E '^(Passed|Failed|Skipped)!'
    done
  }
  for n in 1 2 3 4; do lane & done; wait
  ```

- [ ] **Full unit suite on macOS:** `ALSOFT_DRIVERS=null dotnet test DTXMania.Test/DTXMania.Test.csproj` reports zero failures.
- [ ] **Formatting:** `dotnet format DTXMania.Test/DTXMania.Test.csproj --verify-no-changes` exits 0.
- [ ] **CI:** `build-and-test-macos` and `build-and-test-windows` pass on the final PR commit, and the four tests above are reported as Passed, not Skipped, in the macOS log.
- [ ] **Scope:** `git diff --stat origin/main -- DTXMania.Game` prints nothing.
