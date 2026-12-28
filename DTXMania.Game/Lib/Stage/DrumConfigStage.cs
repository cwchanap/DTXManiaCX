using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using DTXMania.Game.Lib.Config;
using DTXMania.Game.Lib.Input;
using DTXMania.Game.Lib.Resources;
using DTXMania.Game.Lib.Stage.DrumConfig;
using DTXMania.Game.Lib.UI;
using DTXMania.Game.Lib.UI.Layout;
using L = DTXMania.Game.Lib.UI.Layout.DrumConfigUILayout;
using InputButtonState = DTXMania.Game.Lib.Input.ButtonState;
using XnaButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace DTXMania.Game.Lib.Stage
{
    /// <summary>
    /// Drum Key Mapping page: the kit on the left, one bindings row per lane on the right. A CX
    /// Neon theme gets its own look (<see cref="NeonDrumConfigView"/>), where the rows are a
    /// summary and the plate below the kit holds the selected lane's chips.
    /// Enter (or a click on a row or piece) listens on the selected lane and every key, pad or
    /// MIDI note hit is appended to it until Esc. Left/Right focus a binding chip, Del removes
    /// it, -/+ change a MIDI chip's velocity threshold. While not listening, a hit on a bound
    /// input lights its lane (a live hit test). Config is the single source of truth: every
    /// edit goes straight through ConfigManager (live-apply + deferred save) and Back flushes
    /// the save on the way out. There is no working copy.
    /// Pads double as system keys while browsing (<see cref="DrumPadSystemKeys"/>: HT/LT move,
    /// CY/RD listen for one hit, LC leaves) and still light their lane. While listening every
    /// hit is a capture, so pad commands are ignored. Reset to defaults asks first and only the keyboard
    /// or mouse can reset or answer: CX ships no default MIDI bindings, so a stray cymbal there
    /// would strand a drum-only player.
    /// </summary>
    public class DrumConfigStage : BaseStage
    {
        private const int ResetFocusIndex = L.LaneCount;
        private const int FocusCount = L.LaneCount + 1;

        private readonly IConfigManager _configManager;
        private readonly DrumCaptureSession _capture;
        private bool _oneShotListen;
        private IInputManager? _input;

        private SpriteBatch? _spriteBatch;
        private DrumConfigRenderer? _renderer;
        private NeonDrumConfigView? _neonView;

        // Follows the layout on screen: click areas, pad names and the idle text.
        private DrumConfigAreas _areas = DrumConfigAreas.Classic(usesPadIcons: false);

        // Focus: 0..9 = lane rows (gameplay order), 10 = Reset. _chipIndex is the focused binding
        // in the focused lane's sorted list (-1 when the lane has none).
        private int _focusIndex;
        private int _chipIndex = -1;
        private int _hoveredLane = -1;
        private bool _resetHovered;

        // Live hit test: each lane lights with its own last hit for HitFlashSeconds, so pads hit
        // together (kick + hi-hat) all show.
        private readonly double[] _flashTimers = new double[L.LaneCount];
        private readonly string?[] _flashTexts = new string?[L.LaneCount];

        // Status-line notice (added, removed, reset, unbound note), shown for NoticeSeconds.
        private string? _notice;
        private DrumStatusTone _noticeTone;
        private double _noticeTimer;

        private MouseState _previousMouse;
        private IReadOnlyList<DrumBindingRow> _rows = Array.Empty<DrumBindingRow>();
        // The selected lane's chips on the Neon plate; null on the classic page or with Reset focused.
        private DrumBindingRow? _plate;

        private readonly ConfirmPrompt _resetPrompt = new(
            "RESET DRUM BINDINGS?",
            "Every lane goes back to its default keyboard key.\nAll MIDI pad bindings and velocity thresholds are removed.",
            "RESET",
            acceptPads: false);

        public override StageType Type => StageType.DrumConfig;

        public DrumConfigStage(IStageGame game) : base(game)
        {
            _configManager = game.ConfigManager ?? throw new InvalidOperationException("ConfigManager not found");
            // Borrow the shared manager like the other stages do; OnActivate re-reads it.
            _input = game.InputManager;
            // The capture checks reserved keys against the RUNTIME system map, which always
            // mirrors Config (ConfigManager.SystemKeyBindingsChanged -> InputManager reload).
            _capture = new DrumCaptureSession(() =>
                _input?.GetKeyMappingSnapshot() ?? new Dictionary<Keys, InputCommandType>());
        }

        /// <summary>Overridable, like <see cref="CreateClassicRenderer"/>, so tests can activate the page without a device.</summary>
        [ExcludeFromCodeCoverage]
        protected virtual SpriteBatch? CreateSpriteBatch() => new(_game.GraphicsDevice);

        [ExcludeFromCodeCoverage]
        protected virtual DrumConfigRenderer? CreateClassicRenderer() =>
            new(_game.GraphicsDevice, _game.ResourceManager, Logger);

        /// <summary>The Neon view when the theme asks for it and everything it needs is there, else the classic page.</summary>
        private void ChooseLayout()
        {
            if (DrumConfigNeonLayout.UsesNeonLayout(_game.ResourceManager.CurrentTheme ?? SkinTheme.Empty))
                _neonView = NeonDrumConfigView.TryCreate(_game.ResourceManager, Logger);
            if (_neonView != null)
            {
                _areas = DrumConfigAreas.Neon;
                return;
            }
            _renderer = CreateClassicRenderer();
            _areas = DrumConfigAreas.Classic(_renderer?.UsesPadIcons == true);
        }

        protected override void OnActivate()
        {
            _spriteBatch = CreateSpriteBatch();
            ChooseLayout();
            _input = _game.InputManager;

            _capture.Stop();
            _resetPrompt.Close();
            SelectLane(0);
            _hoveredLane = -1;
            _resetHovered = false;
            Array.Clear(_flashTimers);
            Array.Clear(_flashTexts);
            _notice = null;
            _noticeTimer = 0;
            _previousMouse = Mouse.GetState();
            RebuildRows();
        }

        [ExcludeFromCodeCoverage]
        protected override void OnUpdate(double deltaTime) => Step(deltaTime, Mouse.GetState());

        /// <summary>
        /// One frame of input. GraphicsDevice-free (the mouse state is passed in) so the whole
        /// page flow is unit-testable headlessly.
        /// </summary>
        private void Step(double deltaTime, MouseState mouse)
        {
            TickTimers(deltaTime);

            bool leftClick = mouse.LeftButton == XnaButtonState.Pressed
                             && _previousMouse.LeftButton == XnaButtonState.Released;
            bool rightClick = mouse.RightButton == XnaButtonState.Pressed
                              && _previousMouse.RightButton == XnaButtonState.Released;
            _previousMouse = mouse;

            // The page is drawn into the 1280x720 virtual target and letterboxed, so map the window
            // mouse into virtual space. A point on the letterbox bars maps to null (no hit).
            var point = _game.MapMouseToVirtual(mouse.Position);
            _hoveredLane = point is { } hp && !_resetPrompt.IsOpen ? _areas.HitTestLane(hp) : -1;
            _resetHovered = point is { } rp && !_resetPrompt.IsOpen && _areas.Reset.Contains(rp);

            // Every press this frame (keys, pads, MIDI), including MCP/E2E-injected ones whose
            // release lands in the same frame. Drained once and shared by every mode.
            var pressed = _input?.ConsumePressedButtons()
                          ?? Array.Empty<InputButtonState>();

            if (_resetPrompt.IsOpen)
            {
                if (_resetPrompt.Update(_input, point, leftClick) == ConfirmPromptResult.Confirmed)
                    ResetDrumBindingsToDefault();
            }
            else if (_capture.IsListening)
                StepListening(pressed, leftClick, rightClick, point);
            else
                StepBrowsing(pressed, leftClick, point);

            RebuildRows();
        }

        private void StepBrowsing(IReadOnlyList<InputButtonState> pressed, bool leftClick, Point? point)
        {
            int tabs = 0;
            int velocityDelta = 0;
            bool remove = false;
            var drumMap = _input?.KeyBindings.ButtonToLane;
            foreach (var button in pressed)
            {
                // A bound input lights its lane and is never an edit key. A pad may also have
                // raised a system command (HT/LT/CY/RD/LC), which the checks below read.
                if (drumMap != null && drumMap.TryGetValue(button.Id, out var lane))
                {
                    Flash(lane, button);
                    continue;
                }

                switch (button.Id)
                {
                    // Tab is read from the pressed feed (not IsKeyPressed) so every injected
                    // press counts even when its release drains in the same frame; each press is
                    // one focus step (the E2E reset walk sends ten in a row).
                    case "Key.Tab": tabs++; break;
                    case "Key.Delete": remove = true; break;
                    case "Key.OemMinus": case "Key.Subtract": velocityDelta--; break;
                    case "Key.OemPlus": case "Key.Add": velocityDelta++; break;
                    default:
                        if (KeyBindings.TryParseMidiButtonId(button.Id, out var note))
                            ShowNotice($"MIDI {note} is not bound to a lane.", DrumStatusTone.Hint);
                        break;
                }
            }

            if (_input?.IsBackActionTriggered() == true)
            {
                ExitStage();
                return;
            }

            if (_input?.IsCommandPressed(InputCommandType.MoveDown) == true)
                MoveFocus(1);
            else if (_input?.IsCommandPressed(InputCommandType.MoveUp) == true)
                MoveFocus(-1);
            for (int i = 0; i < tabs; i++)
                MoveFocus(1);

            if (_input?.IsCommandPressed(InputCommandType.MoveRight) == true)
                MoveChip(1);
            else if (_input?.IsCommandPressed(InputCommandType.MoveLeft) == true)
                MoveChip(-1);

            if (remove)
                RemoveFocusedChip();
            if (velocityDelta != 0)
                AdjustFocusedChipVelocity(velocityDelta);

            if (leftClick && point is { } p && HandleBrowseClick(p))
                return;

            if (_input?.IsCommandPressed(InputCommandType.Activate) == true)
            {
                if (_focusIndex != ResetFocusIndex)
                    StartListening(_focusIndex, oneShot: _input.IsPadCommandPressed(InputCommandType.Activate));
                else if (_input.IsPadCommandPressed(InputCommandType.Activate))
                    ShowNotice("Reset needs Enter or a click, not a pad.", DrumStatusTone.Hint);
                else
                    OpenResetPrompt();
            }
        }

        /// <summary>Mouse click while browsing; true when the click hit something.</summary>
        private bool HandleBrowseClick(Point p)
        {
            if (_areas.Reset.Contains(p))
            {
                OpenResetPrompt();
                return true;
            }
            if (_areas.Exit.Contains(p))
            {
                ExitStage();
                return true;
            }
            if (_areas.PlateButton.Contains(p) && _focusIndex != ResetFocusIndex)
            {
                StartListening(_focusIndex);
                return true;
            }

            // Hit-test the chips as they were last drawn, so a click lands on what the user saw.
            int rowLane = _areas.HitTestRow(p);
            if ((rowLane >= 0 && rowLane < _rows.Count && ClickChip(_rows[rowLane], p))
                || (_plate != null && ClickChip(_plate, p)))
                return true;

            int lane = _areas.HitTestLane(p);
            if (lane < 0)
                return false;
            SelectLane(lane);
            StartListening(lane);
            return true;
        }

        /// <summary>Focuses the row's chip under the point, or presses its control; false when there is none.</summary>
        private bool ClickChip(DrumBindingRow row, Point p)
        {
            if (DrumBindingList.HitTestChip(row, p.X, p.Y) is not { Kind: not DrumChipKind.Listening } chip)
                return false;

            SelectLane(row.Lane, chip.Index);
            if (chip.Remove.Contains(p))
                RemoveFocusedChip();
            else if (chip.Decrement.Contains(p))
                AdjustFocusedChipVelocity(-1);
            else if (chip.Increment.Contains(p))
                AdjustFocusedChipVelocity(1);
            return true;
        }

        private void StepListening(IReadOnlyList<InputButtonState> pressed, bool leftClick, bool rightClick, Point? point)
        {
            // Every pad hit is a capture while an Enter or click listen is on, so there only Esc
            // stops it. A pad-started listen also stops on LC, the pad's Back everywhere else,
            // rather than unbind it; such a listen can't move the LC pad (Enter or a click can).
            if (rightClick || (_input?.IsBackActionTriggered() == true
                               && (_oneShotListen || !_input.IsPadCommandPressed(InputCommandType.Back))))
            {
                StopListening();
                return;
            }

            if (leftClick && point is { } p)
            {
                if (_areas.Reset.Contains(p))
                {
                    StopListening();
                    OpenResetPrompt();
                    return;
                }
                if (_areas.Exit.Contains(p) || _areas.PlateButton.Contains(p))
                {
                    StopListening();
                    return;
                }

                int lane = _areas.HitTestLane(p);
                if (lane >= 0 && lane != _capture.Lane)
                {
                    SelectLane(lane);
                    StartListening(lane);
                    return;
                }
            }

            foreach (var button in pressed)
            {
                int lane = _capture.Lane;
                var outcome = _capture.TryCapture(button);
                if (outcome != DrumCaptureOutcome.Captured)
                    continue;
                OnCaptured(button, lane);
                if (_oneShotListen)
                {
                    StopListening();
                    break;
                }
            }
        }

        private void OnCaptured(InputButtonState button, int lane)
        {
            int previousLane = _input?.KeyBindings.GetLane(button.Id) ?? -1;
            ApplyCapture(button.Id, lane);
            Flash(lane, button);

            var label = FormatButton(button.Id);
            if (previousLane == lane)
                ShowNotice($"{label} is already on {PadName(lane)}.", DrumStatusTone.Hint);
            else if (previousLane >= 0 && GetBindings(previousLane).Count == 0)
                ShowNotice($"Moved {label} from {PadName(previousLane)} to {PadName(lane)}. "
                    + $"{PadName(previousLane)} has no binding now.", DrumStatusTone.Danger);
            else if (previousLane >= 0)
                ShowNotice($"Moved {label} from {PadName(previousLane)} to {PadName(lane)}.", DrumStatusTone.Success);
            else
                ShowNotice($"Added {label} to {PadName(lane)}.", DrumStatusTone.Success);

            var bindings = GetBindings(lane);
            _chipIndex = IndexOf(bindings, button.Id);
        }

        // ---- Focus ----

        private void SelectLane(int lane, int chipIndex = 0)
        {
            _focusIndex = lane;
            int count = GetBindings(lane).Count;
            _chipIndex = count == 0 ? -1 : Math.Clamp(chipIndex, 0, count - 1);
        }

        private void MoveFocus(int delta)
        {
            int next = ((_focusIndex + delta) % FocusCount + FocusCount) % FocusCount;
            if (next == ResetFocusIndex)
            {
                _focusIndex = ResetFocusIndex;
                _chipIndex = -1;
            }
            else
            {
                SelectLane(next);
            }
        }

        private void MoveChip(int delta)
        {
            if (_focusIndex == ResetFocusIndex)
                return;
            int count = GetBindings(_focusIndex).Count;
            if (count > 0)
                _chipIndex = Math.Clamp(_chipIndex + delta, 0, count - 1);
        }

        private string? FocusedButtonId()
        {
            if (_focusIndex == ResetFocusIndex || _chipIndex < 0)
                return null;
            var bindings = GetBindings(_focusIndex);
            return _chipIndex < bindings.Count ? bindings[_chipIndex] : null;
        }

        /// <summary>
        /// Keyboard and mouse listens stay on until Esc, so several pads can go on one lane. A
        /// listen a pad started (CY/RD) takes one hit and stops, so a pad-only player can bind
        /// and then leave with LC, and a stray hit moves at most one pad (NX also stops after
        /// one capture).
        /// </summary>
        private void StartListening(int lane, bool oneShot = false)
        {
            _capture.Start(lane);
            _oneShotListen = oneShot;
            _notice = null;
        }

        private void StopListening()
        {
            _capture.Stop();
        }

        // ---- Chip edits ----

        private void RemoveFocusedChip()
        {
            var id = FocusedButtonId();
            if (id == null)
                return;
            int lane = _focusIndex;
            RemoveBindingFromConfig(id);
            if (GetBindings(lane).Count == 0)
                ShowNotice($"Removed {FormatButton(id)} from {PadName(lane)}. "
                    + $"{PadName(lane)} has no binding now.", DrumStatusTone.Danger);
            else
                ShowNotice($"Removed {FormatButton(id)} from {PadName(lane)}.", DrumStatusTone.Hint);
            SelectLane(lane, _chipIndex);
        }

        private void AdjustFocusedChipVelocity(int delta)
        {
            var id = FocusedButtonId();
            if (id != null && KeyBindings.TryParseMidiButtonId(id, out var note))
                AdjustMidiVelocityThreshold(note, delta);
        }

        // ---- Live hit test and notices ----

        private void Flash(int lane, InputButtonState button)
        {
            if (lane < 0 || lane >= L.LaneCount)
                return;
            _flashTimers[lane] = L.HitFlashSeconds;
            _flashTexts[lane] = FormatHit(button);
        }

        /// <summary>"HIT  KEY A" or "HIT  MIDI 38  VEL 96" (velocity is 0..1 in the feed).</summary>
        private static string FormatHit(InputButtonState button)
        {
            var text = "HIT  " + FormatButton(button.Id);
            if (KeyBindings.TryParseMidiButtonId(button.Id, out _))
                text += $"  VEL {(int)MathF.Round(Math.Clamp(button.Velocity, 0f, 1f) * 127f)}";
            return text;
        }

        private static string FormatButton(string buttonId)
        {
            var (prefix, value) = DrumBindingList.ChipText(buttonId);
            return $"{prefix} {value}";
        }

        private void ShowNotice(string text, DrumStatusTone tone)
        {
            _notice = text;
            _noticeTone = tone;
            _noticeTimer = L.NoticeSeconds;
        }

        private void TickTimers(double deltaTime)
        {
            _capture.Tick(deltaTime);
            for (int lane = 0; lane < L.LaneCount; lane++)
            {
                if (_flashTimers[lane] > 0)
                    _flashTimers[lane] = Math.Max(0, _flashTimers[lane] - deltaTime);
            }
            if (_noticeTimer > 0)
            {
                _noticeTimer = Math.Max(0, _noticeTimer - deltaTime);
                if (_noticeTimer == 0)
                    _notice = null;
            }
        }

        /// <summary>The status line under the bindings list for the current state.</summary>
        private DrumStatusLine BuildStatusLine()
        {
            if (_capture.ConflictMessage is { } conflict)
                return new DrumStatusLine(conflict, DrumStatusTone.Danger);
            if (_notice != null)
                return new DrumStatusLine(_notice, _noticeTone);
            if (_capture.IsListening)
                return new DrumStatusLine("Listening for ", DrumStatusTone.Accent,
                    PadName(_capture.Lane),
                    _oneShotListen ? ": next hit is added. LC/Esc cancels." : ": hit a pad or key to add it. Esc stops.");
            // Only the Neon page has a plate, which does not scroll by itself.
            var idle = _plate is { HiddenCount: > 0 }
                ? DrumConfigNeonLayout.Status.IdleOverflow : _areas.IdleStatus;
            return new DrumStatusLine(idle, DrumStatusTone.Hint);
        }

        /// <summary>Header MIDI status: the first device name (plus a count), or none.</summary>
        private static (string Text, bool Connected) FormatMidiDeviceStatus(IReadOnlyList<string>? deviceNames)
        {
            if (deviceNames == null || deviceNames.Count == 0)
                return ("No device (keyboard works)", false);
            if (deviceNames.Count == 1)
                return (deviceNames[0], true);
            return ($"{deviceNames[0]} +{deviceNames.Count - 1} more", true);
        }

        // ---- Rows ----

        private IReadOnlyList<string> GetBindings(int lane) =>
            _input == null
                ? Array.Empty<string>()
                : DrumBindingList.GetBindings(_input.KeyBindings.ButtonToLane, lane);

        private static int IndexOf(IReadOnlyList<string> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == id)
                    return i;
            }
            return list.Count > 0 ? 0 : -1;
        }

        private string PadName(int lane) => _areas.PadNames[lane];

        /// <summary>Lays out all ten rows from the live bindings (shared by Draw and click hit-tests).</summary>
        private void RebuildRows()
        {
            if (_neonView != null)
            {
                RebuildNeonRows(_neonView.ChipSizes);
                return;
            }

            var rows = new DrumBindingRow[L.LaneCount];
            for (int lane = 0; lane < L.LaneCount; lane++)
            {
                rows[lane] = DrumBindingList.LayoutRow(
                    lane,
                    GetBindings(lane),
                    note => _configManager.GetMidiVelocityThreshold(note),
                    lane == _focusIndex ? _chipIndex : -1,
                    _capture.IsListening && _capture.Lane == lane,
                    MeasureMono);
            }
            _rows = rows;
        }

        /// <summary>The Neon rows are summaries; the selected lane's bindings go on the plate.</summary>
        private void RebuildNeonRows(DrumChipSizes sizes)
        {
            var rows = new DrumBindingRow[L.LaneCount];
            for (int lane = 0; lane < L.LaneCount; lane++)
                rows[lane] = DrumConfigNeonLayout.Rows.Summarize(lane, GetBindings(lane), sizes.MeasureValue);
            _rows = rows;

            // While listening the plate says so itself, and its chips cannot be edited.
            _plate = _focusIndex == ResetFocusIndex ? null : DrumBindingList.LayoutChips(
                _focusIndex, DrumConfigNeonLayout.Plate.Box, DrumConfigNeonLayout.Plate.ChipArea,
                GetBindings(_focusIndex), note => _configManager.GetMidiVelocityThreshold(note),
                focusedChip: _capture.IsListening ? -1 : _chipIndex, shownChip: _chipIndex,
                listening: false, sizes);
        }

        private float MeasureMono(string text) => _renderer?.MeasureMono(text) ?? text.Length * 8f;

        [ExcludeFromCodeCoverage]
        protected override void OnDraw(double deltaTime)
        {
            if (_spriteBatch == null || (_renderer == null && _neonView == null))
                return;

            var view = new DrumConfigView
            {
                Rows = _rows,
                Plate = _plate,
                SelectedLane = _focusIndex == ResetFocusIndex ? -1 : _focusIndex,
                ResetFocused = _focusIndex == ResetFocusIndex,
                HoveredLane = _hoveredLane,
                ResetHovered = _resetHovered,
                ListeningLane = _capture.IsListening ? _capture.Lane : -1,
                LeftCymbalStops = _oneShotListen,
                Flash = Array.ConvertAll(_flashTimers, t => (float)(t / L.HitFlashSeconds)),
                FlashText = _flashTexts,
                Status = BuildStatusLine(),
                Midi = FormatMidiDeviceStatus(_input?.ConnectedMidiDeviceNames),
                ResetPrompt = _resetPrompt,
            };

            if (_neonView != null)
            {
                _neonView.Draw(_spriteBatch, view); // opens its own batches
                return;
            }

            _spriteBatch.Begin();
            _renderer!.Draw(_spriteBatch, view);
            _spriteBatch.End();
        }

        // ---- Edit helpers (persist-on-edit: Config is truth, edits apply immediately via setters) ----

        /// <summary>Back = exit. Flushes any pending deferred save, then returns to ConfigStage.</summary>
        private void ExitStage()
        {
            _configManager.FlushPendingSave();
            ChangeStage(StageType.Config, new InstantTransition());
        }

        /// <summary>Binds <paramref name="buttonId"/> to <paramref name="lane"/> in Config, then
        /// immediately evicts that key from the system map if it is a keyboard key (Decision 3:
        /// capture-time eviction is permanent, no restore on undo).</summary>
        private void ApplyCapture(string buttonId, int lane)
        {
            if (_input == null) return;
            var kb = _input.KeyBindings.Clone();
            kb.BindButton(buttonId, lane);
            _configManager.SetKeyBindings(kb);
            EvictSystemKey(buttonId);
        }

        private void RemoveBindingFromConfig(string buttonId)
        {
            if (_input == null) return;
            var kb = _input.KeyBindings.Clone();
            kb.UnbindButton(buttonId);
            _configManager.SetKeyBindings(kb);
            // No system-key restore (Decision 3): eviction was permanent.
            // An unbound note has no velocity control left, so drop its threshold; otherwise a
            // high one would filter the note out of the next capture.
            if (KeyBindings.TryParseMidiButtonId(buttonId, out var note))
                _configManager.SetMidiVelocityThreshold(note, 0);
        }

        private void AdjustMidiVelocityThreshold(int noteNumber, int delta)
        {
            if (noteNumber < 0 || noteNumber > 127)
                return;

            var current = _configManager.GetMidiVelocityThreshold(noteNumber);
            var next = Math.Clamp(current + delta, 0, 127);
            _configManager.SetMidiVelocityThreshold(noteNumber, next);
        }

        private void OpenResetPrompt()
        {
            _focusIndex = ResetFocusIndex;
            _chipIndex = -1;
            _resetPrompt.Open();
        }

        private void ResetDrumBindingsToDefault()
        {
            if (_input == null) return;
            var kb = new KeyBindings();
            kb.LoadDefaultBindings();
            _configManager.SetKeyBindings(kb);
            EvictSystemKeysForDrumBindings(kb);
            // Same rule as removing a chip: a note the reset unbinds loses its threshold.
            foreach (var note in new List<int>(_configManager.Config.MidiVelocityThresholds.Keys))
            {
                if (kb.GetLane(KeyBindings.CreateMidiButtonId(note)) < 0)
                    _configManager.SetMidiVelocityThreshold(note, 0);
            }
            ShowNotice("Drum bindings reset to defaults.", DrumStatusTone.Success);
        }

        /// <summary>Evicts a single keyboard key from the system map if it was just claimed by a drum lane.</summary>
        private void EvictSystemKey(string buttonId)
        {
            if (!KeyBindings.IsKeyboardButtonId(buttonId)) return;
            if (!Enum.TryParse(buttonId.Substring(4), out Keys k)) return;
            var snap = new Dictionary<Keys, InputCommandType>(_input!.GetKeyMappingSnapshot());
            if (snap.Remove(k)) _configManager.SetSystemKeyBindings(snap);
        }

        /// <summary>Evicts any system keys claimed by the given drum bindings (used after reset-to-defaults).</summary>
        private void EvictSystemKeysForDrumBindings(KeyBindings kb)
        {
            var snap = new Dictionary<Keys, InputCommandType>(_input!.GetKeyMappingSnapshot());
            bool changed = false;
            foreach (var id in kb.ButtonToLane.Keys)
            {
                if (KeyBindings.IsKeyboardButtonId(id) && Enum.TryParse(id.Substring(4), out Keys k))
                    changed |= snap.Remove(k);
            }
            if (changed) _configManager.SetSystemKeyBindings(snap);
        }

        protected override void OnDeactivate()
        {
            // Persist-on-edit safety net: flush any pending deferred save when leaving the stage.
            // Back already flushes via ExitStage; this covers other deactivation paths.
            _configManager.FlushPendingSave();
            _capture.Stop();
            _resetPrompt.Close();
            ReleaseGraphics();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                ReleaseGraphics();
            base.Dispose(disposing);
        }

        private void ReleaseGraphics()
        {
            _neonView?.Release();
            _neonView = null;
            _plate = null;
            _renderer?.Dispose();
            _renderer = null;
            _spriteBatch?.Dispose();
            _spriteBatch = null;
        }
    }
}
