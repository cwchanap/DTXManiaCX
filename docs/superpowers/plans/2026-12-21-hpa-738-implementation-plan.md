# [HPA-738] Implementation Plan: Make the playing-sound test fixture independent of wall-clock time

**Design spec:** [docs/superpowers/specs/2026-12-21-hpa-738-design.md](../specs/2026-12-21-hpa-738-design.md)
**Linear issue:** [HPA-738](https://linear.app/cwchanap/issue/HPA-738/test-fix-timing-flake-in-gameplayaudiosession-stopall-audio-instance)
**Branch / PR:** `jack65786656/hpa-738-test-fix-timing-flake-in` (single PR)

One helper edit and one new test file, all in `DTXMania.Test`. No production code changes.

All fixture edits are in `DTXMania.Test/Helpers/AudioTestAttributes.cs`.

## 1. Add the failing regression test

- [ ] In `PlayingSoundInstance`, replace `s_silencePcm` and its comment. The test needs the constant to compile. Keep the length at one second for now, so a short stall cannot end the unlooped sound before the test reaches its first check:

  ```csharp
  internal const int BufferDurationMs = 1000;

  // Mono PCM16 silence: a real source needs a real buffer. Create() loops
  // it, so playback never ends on its own during a slow test.
  private static readonly byte[] s_silencePcm = new byte[44100 * 2 * BufferDurationMs / 1000];
  ```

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
              Assert.True(playing.Instance.IsLooped);

              // Longer than the buffer; extra delay cannot fail this.
              Thread.Sleep(PlayingSoundInstance.BufferDurationMs + 150);

              Assert.Equal(SoundState.Playing, playing.Instance.State);
          }
      }
  }
  ```

- [ ] Run it and confirm it fails on the `IsLooped` check (`Expected: True`, `Actual: False`):

  ```sh
  ALSOFT_DRIVERS=null dotnet test DTXMania.Test/DTXMania.Test.csproj \
    --filter "FullyQualifiedName~PlayingSoundInstanceTests"
  ```

## 2. Fix the fixture

- [ ] Change `BufferDurationMs` from `1000` to `100`.
- [ ] Replace the body of `PlayingSoundInstance.Create()`. It now loops the instance and disposes it on every failure:

  ```csharp
  var effect = CreateEffect();
  SoundEffectInstance? instance = null;
  try
  {
      instance = effect.CreateInstance();
      instance.IsLooped = true;
      instance.Play();
      if (instance.State != SoundState.Playing)
      {
          throw new InvalidOperationException(
              "SoundEffectInstance did not reach the Playing state.");
      }
      return new PlayingSoundInstance(effect, instance);
  }
  catch
  {
      instance?.Dispose();
      effect.Dispose();
      throw;
  }
  ```

- [ ] Replace the body of the `try` block in `AudioTestGate.ProbeAvailability()`:

  ```csharp
  using var playing = PlayingSoundInstance.Create();
  return true;
  ```

- [ ] In `AudioTestGate`, skip the probe when a positive `null` entry is configured. OpenAL Soft trims whitespace around comma-separated driver entries, and backend names are case-sensitive:

  ```csharp
  // CI selects the null driver, which needs no audio hardware. A failure
  // there is a real bug, so run the tests and let them fail, not skip.
  private static readonly Lazy<bool> s_isAvailable = new(() =>
      IsNullDriverConfigured(Environment.GetEnvironmentVariable("ALSOFT_DRIVERS")) || ProbeAvailability());

  internal static bool IsNullDriverConfigured(string? drivers)
      => drivers?.Split(',', StringSplitOptions.TrimEntries)
          .Any(static entry => entry == "null") == true;
  ```

- [ ] Change `CreateEffect()` from `internal` to `private`.
- [ ] Rerun the test from step 1 and confirm it passes.

## 3. Commit

- [ ] `fix: loop silent test audio so stalls cannot end it (HPA-738)`

## E2E Acceptance Criteria

Every check is automated and run by the agent. This ticket changes test code only, so the game MCP tools have nothing to exercise and no screenshot check applies. The end-to-end flow here is the unit suite in CI, read through the GitHub MCP tools or `gh`.

- [ ] **Regression test:** `Create_WhenTestStallsPastBufferLength_ShouldStillBePlaying` fails before step 2 and passes after it.
- [ ] **A broken fixture fails, not skips:** temporarily delete `instance.Play();` from `Create()` and run the command from step 1 under `ALSOFT_DRIVERS=null`. The test must be reported as Failed with `SoundEffectInstance did not reach the Playing state.` Restore the line and confirm the test passes.
- [ ] **Repeated macOS runs, as the ticket asks:** run the new test and the three affected tests 20 times. The script exits non-zero if any run fails, crashes or skips a test:

  ```bash
  dotnet build DTXMania.Test/DTXMania.Test.csproj || exit 1
  export ALSOFT_DRIVERS=null
  out=$(mktemp -d)
  seq 20 | xargs -P 4 -I{} sh -c 'dotnet test DTXMania.Test/DTXMania.Test.csproj --no-build \
    --filter "FullyQualifiedName~PlayingSoundInstanceTests|FullyQualifiedName~ShouldStopLiveBgmAndChip" \
    > "$1/$2.log" 2>&1' _ "$out" {} &&
    [ "$(cat "$out"/*.log | grep -cE 'Passed! .*Failed: +0, Passed: +4, Skipped: +0,')" -eq 20 ] &&
    echo "20/20 runs passed" || { echo "FAILED, see $out"; false; }
  ```

- [ ] **Full unit suite on macOS:** `ALSOFT_DRIVERS=null dotnet test DTXMania.Test/DTXMania.Test.csproj` reports zero failures.
- [ ] **Formatting:** `dotnet format --verify-no-changes`, run from the repo root as in CI, exits 0.
- [ ] **CI:** mark the PR ready for review, because both desktop jobs skip draft PRs. `build-and-test-macos` and `build-and-test-windows` then pass on the final commit, and both logs report the four tests above as Passed, not Skipped.
- [ ] **Scope:** `git diff --stat origin/main...HEAD -- DTXMania.Game` prints nothing.
