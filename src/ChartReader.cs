using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace LaneReaderV2
{
    /// <summary>
    /// 通过反射实时读取《冰与火之舞》内存中的关卡砖块列表、音频时钟、局部速度与长条信息。
    /// </summary>
    public sealed class ChartReader
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public const double StrikePopSeconds = 0.3;

        private PropertyInfo _lmInstance;
        private FieldInfo _lmListFloors;
        private FieldInfo _lmBpm;

        private FieldInfo _floorSeqId;
        private FieldInfo _floorEntryTime;
        private FieldInfo _floorEntryAngle;
        private FieldInfo _floorExitAngle;
        private FieldInfo _floorEntryBeat;
        private FieldInfo _floorAngleLength;
        private FieldInfo _floorSpeed;
        private FieldInfo _floorGrade;
        private FieldInfo _floorMidSpin;
        private FieldInfo _floorIsFake;
        private FieldInfo _floorHoldLength;

        private PropertyInfo _conductorInstance;
        private PropertyInfo _conductorSongPosProp;
        private FieldInfo _conductorSongPosField;
        private FieldInfo _conductorDspTimeSong;
        private FieldInfo _conductorHasSongStarted;
        private FieldInfo _conductorBpm;
        private FieldInfo _conductorSong;
        private PropertyInfo _songPitch;

        private FieldInfo _ctrlSpeed;
        private FieldInfo _ctrlPlayerOne;
        private FieldInfo _planetSystem;
        private PropertyInfo _planetSystemSpeedProp;
        private FieldInfo _planetSystemSpeedField;
        private PropertyInfo _ctrlInstance;
        private PropertyInfo _ctrlPaused;
        private FieldInfo _ctrlCurrentState;
        private FieldInfo _ctrlCurrentSeqId;

        private FieldInfo _editorInstance, _editorSelectedFloor;
        private PropertyInfo _editorPlayMode;
        private PropertyInfo _editorPausedInPlay;

        private static readonly string[] FrozenStates = new string[3] { "Fail", "Fail2", "Won" };
        private static readonly string[] PreSongStates = new string[4] { "None", "Start", "Checkpoint", "Countdown" };
        private static readonly string[] StandingStates = new string[4] { "Start", "Countdown", "PlayerControl", "Checkpoint" };

        private bool _reflectionReady;
        private bool _reflectionFailed;
        private string _diagnostic = "not initialised";

        private readonly List<Note> _notes = new List<Note>();
        private readonly List<BeatLine> _beatLines = new List<BeatLine>();
        private object _lastFloorList;
        private int _lastFloorCount = -1;
        private double _firstHitTime;
        private double _lastHitTime;
        private readonly HashSet<int> _cleared = new HashSet<int>();
        private int _generation;
        private double _frozenAt = double.NaN;
        private double _previousRaw = double.NaN;
        private bool _clockMoved;
        private double _displayTime;
        private bool _displayTimeValid;
        private int _runStartSeqId = -1;
        private bool _sawRunEnd;
        private bool _editorWasRunning;
        private bool HasEditor(){
            object editor=ReadStatic(_editorInstance);
            return editor!=null && !editor.Equals(null);
        }
        private double[] _tileBpm = new double[0];
        private int _tileBpmKnown;

        public IList<Note> Notes => _notes;
        public IList<BeatLine> BeatLines => _beatLines;
        public int Count => _notes.Count;
        public double FirstHitTime => _firstHitTime;
        public double LastHitTime => _lastHitTime;
        public string Diagnostic => _diagnostic;
        public bool Ready => _notes.Count > 0;
        public string StateName => CurrentState();
        public int Generation => _generation;
        public bool ClockFrozen => !double.IsNaN(_frozenAt);
        public bool IsEditorAvailable => HasEditor();
        public int RunStartSeqId => _runStartSeqId;

        public double SongPosition()
        {
            object obj = ReadStatic(_conductorInstance);
            if (obj == null)
            {
                return 0.0;
            }
            double num = ReadDouble(obj, _conductorSongPosProp);
            if (double.IsNaN(num))
            {
                num = ReadDouble(obj, _conductorSongPosField);
            }
            if (double.IsNaN(num))
            {
                num = ReadDouble(obj, _conductorDspTimeSong);
            }
            if (!double.IsNaN(num))
            {
                return num;
            }
            return 0.0;
        }

        private static double ReadDouble(object target, MemberInfo member)
        {
            if (target == null || member == null)
            {
                return double.NaN;
            }
            try
            {
                PropertyInfo propertyInfo = member as PropertyInfo;
                if (propertyInfo != null)
                {
                    return ToDouble(propertyInfo.GetValue(target, null));
                }
                FieldInfo fieldInfo = member as FieldInfo;
                if (fieldInfo != null)
                {
                    return ToDouble(fieldInfo.GetValue(target));
                }
            }
            catch
            {
            }
            return double.NaN;
        }

        public void Reset()
        {
            _notes.Clear();
            _lastFloorList = null;
            _lastFloorCount = -1;
            _firstHitTime = 0.0;
            _lastHitTime = 0.0;
            _clockMoved = false;
        }

        private void EnsureReflection()
        {
            if (_reflectionReady || _reflectionFailed)
            {
                return;
            }
            try
            {
                Assembly assembly = null;
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                foreach (Assembly assembly2 in assemblies)
                {
                    if (assembly2.GetName().Name == "Assembly-CSharp")
                    {
                        assembly = assembly2;
                        break;
                    }
                }
                if (assembly == null)
                {
                    _diagnostic = "Assembly-CSharp not loaded";
                    return;
                }
                Type type = assembly.GetType("scrLevelMaker", throwOnError: false);
                Type type2 = assembly.GetType("scrFloor", throwOnError: false);
                Type type3 = assembly.GetType("scrConductor", throwOnError: false);
                Type type4 = assembly.GetType("scrController", throwOnError: false);
                if (type == null || type2 == null || type3 == null || type4 == null)
                {
                    _diagnostic = string.Format("missing types: levelMaker={0} floor={1} conductor={2} controller={3}",
                        type != null, type2 != null, type3 != null, type4 != null);
                    _reflectionFailed = true;
                    Plugin.Log("chart reader disabled: " + _diagnostic);
                    return;
                }
                _lmInstance = type.GetProperty("instance", Any);
                _lmListFloors = type.GetField("listFloors", Any);
                _lmBpm = type.GetField("bpm_forUnityUseOnly", Any);

                _floorSeqId = type2.GetField("seqID", Any);
                _floorEntryTime = type2.GetField("entryTime", Any);
                _floorEntryAngle = type2.GetField("entryangle", Any);
                _floorExitAngle = type2.GetField("exitangle", Any);
                _floorEntryBeat = type2.GetField("entryBeat", Any);
                _floorAngleLength = type2.GetField("angleLength", Any);
                _floorSpeed = type2.GetField("speed", Any);
                _floorGrade = type2.GetField("grade", Any);
                _floorMidSpin = type2.GetField("midSpin", Any);
                _floorIsFake = type2.GetField("isFake", Any);
                _floorHoldLength = type2.GetField("holdLength", Any);

                _conductorInstance = type3.GetProperty("instance", Any);
                _conductorSongPosProp = type3.GetProperty("songposition_minusi", Any);
                _conductorSongPosField = type3.GetField("_songposition_minusi", Any);
                _conductorDspTimeSong = type3.GetField("dspTimeSong", Any);
                _conductorHasSongStarted = type3.GetField("hasSongStarted", Any);
                _conductorBpm = type3.GetField("bpm", Any);
                _conductorSong = type3.GetField("song", Any);

                _ctrlInstance = type4.GetProperty("instance", Any);
                _ctrlPaused = type4.GetProperty("paused", Any);
                _ctrlCurrentState = type4.GetField("currentState", Any);
                _ctrlCurrentSeqId = type4.GetField("currentSeqID", Any);
                _ctrlSpeed = type4.GetField("speed", Any);
                _ctrlPlayerOne = type4.GetField("playerOne", Any);
                if (_ctrlPlayerOne != null)
                {
                    Type fieldType = _ctrlPlayerOne.FieldType;
                    _planetSystem = fieldType.GetField("planetarySystem", Any);
                    if (_planetSystem != null)
                    {
                        Type fieldType2 = _planetSystem.FieldType;
                        _planetSystemSpeedProp = fieldType2.GetProperty("speed", Any);
                        _planetSystemSpeedField = fieldType2.GetField("speed", Any);
                    }
                }
                Type type5 = assembly.GetType("scnEditor", throwOnError: false);
                if (type5 != null)
                {
                    _editorInstance = type5.GetField("instance", Any);
                    _editorSelectedFloor = type5.GetField("selectedFloorCached", Any);
                    _editorPlayMode = type5.GetProperty("playMode", Any);
                    _editorPausedInPlay = type5.GetProperty("pausedInPlayMode", Any);
                }
                if (_lmInstance == null || _lmListFloors == null)
                {
                    _diagnostic = "core members missing (instance / listFloors)";
                    _reflectionFailed = true;
                    Plugin.Log("chart reader disabled: " + _diagnostic);
                    return;
                }
                if (_ctrlPaused == null)
                {
                    _diagnostic = "warning: scrController.paused not found; pause gating disabled";
                }
                _reflectionReady = true;
                _diagnostic = "reflection ready";
            }
            catch (Exception ex)
            {
                _diagnostic = "reflection error: " + ex.Message;
                _reflectionFailed = true;
                Plugin.Log("chart reader disabled: " + _diagnostic);
            }
        }

        public void Poll(bool log)
        {
            EnsureReflection();
            if (!_reflectionReady)
            {
                return;
            }
            object obj = ReadStatic(_lmInstance);
            if (obj == null)
            {
                if (_notes.Count > 0)
                {
                    Reset();
                    if (log)
                    {
                        Plugin.Log("chart cleared (no level)");
                    }
                }
                _diagnostic = "waiting: scrLevelMaker.instance is null";
                return;
            }
            object value = _lmListFloors.GetValue(obj);
            IList list = value as IList;
            if (list != null && list.Count != 0)
            {
                if (!object.ReferenceEquals(value, _lastFloorList) || list.Count != _lastFloorCount)
                {
                    _lastFloorList = value;
                    _lastFloorCount = list.Count;
                    Build(list, log);
                }
                return;
            }
            if (_notes.Count > 0)
            {
                Reset();
                if (log)
                {
                    Plugin.Log("chart cleared (empty floor list)");
                }
            }
            _diagnostic = "waiting: listFloors empty or not a list";
        }

        private string CurrentState()
        {
            object obj = ReadStatic(_ctrlInstance);
            if (obj == null || _ctrlCurrentState == null)
            {
                return "";
            }
            try
            {
                object value = _ctrlCurrentState.GetValue(obj);
                return (value == null) ? "" : value.ToString();
            }
            catch
            {
                return "";
            }
        }

        public bool IsFrozen()
        {
            // During editor playback the controller can still report Fail2
            // from the previous attempt, even as the conductor advances.
            if (HasEditor()) return !EditorPlaying();
            object obj = ReadStatic(_ctrlInstance);
            if (obj != null && _ctrlPaused != null)
            {
                try
                {
                    object value = _ctrlPaused.GetValue(obj, null);
                    if (value is bool && (bool)value)
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }
            string text = CurrentState();
            for (int i = 0; i < FrozenStates.Length; i++)
            {
                if (text == FrozenStates[i])
                {
                    return true;
                }
            }
            return false;
        }

        public bool SongRunning()
        {
            object obj = ReadStatic(_conductorInstance);
            if (obj == null)
            {
                return false;
            }
            if (_conductorHasSongStarted != null)
            {
                try
                {
                    object value = _conductorHasSongStarted.GetValue(obj);
                    if (value is bool)
                    {
                        return (bool)value;
                    }
                }
                catch
                {
                }
            }
            string text = CurrentState();
            for (int i = 0; i < PreSongStates.Length; i++)
            {
                if (text == PreSongStates[i])
                {
                    return false;
                }
            }
            return text.Length > 0;
        }

        public string FrameDiag(float pxPerSecond, float screenHeight, bool frozen, bool frame, bool notes)
        {
            double num = DrawTime();
            double num2 = ((pxPerSecond > 1f) ? ((double)(screenHeight / pxPerSecond)) : 3.0);
            int num3 = 0;
            int num4 = 0;
            int num5 = -1;
            for (int i = 0; i < _notes.Count; i++)
            {
                if (ShouldDraw(i))
                {
                    num4++;
                }
                double num6 = _notes[i].HitTime - num;
                if (num6 >= -0.25 && num6 <= num2)
                {
                    num3++;
                }
                if (num5 < 0 && num6 >= 0.0)
                {
                    num5 = i;
                }
            }
            string text = ((num5 >= 0) ? string.Format("#{0} in {1:F3}s", num5, _notes[num5].HitTime - num) : "none ahead");
            return string.Format("t={0:F3}s raw={1:F3}s win={2:F3}s onscreen={3} {4} frozen={5} | seq={6} drawable={7}/{8} | state={9} song={10} live={11} frame={12} notes={13} editorPlay={14}",
                num, SongPosition(), num2, num3, text, frozen, CurrentSeqId(), num4, _notes.Count,
                CurrentState(), SongRunning() ? 1 : 0, TimelineLive() ? 1 : 0, frame ? 1 : 0, notes ? 1 : 0, EditorPlaying()?1:0);
        }

        public double DrawTime()
        {
            return SongPosition();
        }

        public double RenderTime()
        {
            if (!_displayTimeValid)
            {
                return SongPosition();
            }
            return _displayTime;
        }

        public bool ShouldDraw(int index)
        {
            if (index < 0 || index >= _notes.Count)
            {
                return false;
            }
            if (_cleared.Contains(index))
            {
                return false;
            }
            if (index == 0)
            {
                return false;
            }
            if (_runStartSeqId > 0 && _notes[index].SeqId <= _runStartSeqId)
            {
                return false;
            }
            double num = StrikePopSeconds + Math.Max(0.0, _notes[index].HoldSeconds);
            if (_notes[index].HitTime <= RenderTime() - num)
            {
                return false;
            }
            return true;
        }

        public void NotePlayState(bool playing)
        {
            if (!playing)
            {
                _runStartSeqId = -1;
            }
            else if (_runStartSeqId < 0)
            {
                int num = CurrentSeqId();
                // On a scrub the controller may still point far ahead of
                // the new playhead. Do not suppress future notes by stale ID.
                if(EditorPlaying()){
                    // Play caches the starting floor before clearing the selection.
                    // During the count-in audio precedes it and currentSeqID may be zero.
                    if (_editorSelectedFloor != null && _notes.Count > 0) {
                        try {
                            object value = _editorSelectedFloor.GetValue(ReadStatic(_editorInstance));
                            if (value is int && (int)value > 0 && (int)value <= _notes[_notes.Count-1].SeqId) {
                                _runStartSeqId = (int)value;
                                return;
                            }
                        } catch (Exception) { /* Fall back to the playhead on incompatible game versions. */ }
                    }
                    int lo=1,hi=_notes.Count;
                    while(lo<hi){
                        int mid=lo+(hi-lo)/2;
                        if(_notes[mid].HitTime<RenderTime()-.001)lo=mid+1;
                        else hi=mid;
                    }
                    num=lo>1?_notes[lo-1].SeqId:0;
                }
                if (num >= 0)
                {
                    _runStartSeqId = num;
                }
            }
        }

        public bool Playing()
        {
            if (EditorPlaying())
            {
                return true;
            }
            switch (CurrentState())
            {
                case "Fail":
                case "Fail2":
                case "Won":
                    return false;
                case "PlayerControl":
                case "Checkpoint":
                    return true;
                case "Countdown":
                    return SongRunning();
                default:
                    return false;
            }
        }

        public bool LevelStanding()
        {
            if (HasEditor()) return EditorPlaying();
            if (RunEnded())
            {
                return false;
            }
            string text = CurrentState();
            for (int i = 0; i < StandingStates.Length; i++)
            {
                if (text == StandingStates[i])
                {
                    return true;
                }
            }
            return false;
        }

        public bool TimelineLive()
        {
            if (_clockMoved)
            {
                return SongPosition() >= 0.0;
            }
            return false;
        }

        public bool EditorPlaying()
        {
            object obj = ReadStatic(_editorInstance);
            if (obj == null || obj.Equals(null))
            {
                return false;
            }
            try
            {
                if (_editorPausedInPlay != null)
                {
                    object value = _editorPausedInPlay.GetValue(obj, null);
                    if (value is bool && (bool)value)
                    {
                        return false;
                    }
                }
                if (_editorPlayMode != null)
                {
                    object value2 = _editorPlayMode.GetValue(obj, null);
                    return value2 is bool && (bool)value2;
                }
            }
            catch
            {
            }
            return false;
        }

        public bool RunEnded()
        {
            if (HasEditor()) return false;
            string text = CurrentState();
            return text == "Fail" || text == "Fail2" || text == "Won";
        }

        public bool RunRestarted()
        {
            if (HasEditor()){_sawRunEnd=false;return false;}
            string text = CurrentState();
            if (text.Length == 0)
            {
                return false;
            }
            bool flag = text == "Fail" || text == "Fail2" || text == "Won";
            bool result = _sawRunEnd && !flag;
            _sawRunEnd = flag;
            return result;
        }

        public void ClearNotes()
        {
            if (_cleared.Count != _notes.Count)
            {
                _cleared.Clear();
                for (int i = 0; i < _notes.Count; i++)
                {
                    _cleared.Add(i);
                }
            }
        }

        public void RestoreNotes()
        {
            _cleared.Clear();
        }

        public void ResetRenderClock()
        {
            _cleared.Clear();
            _displayTimeValid=false;
            _editorWasRunning=false;
            _frozenAt = double.NaN;
            _previousRaw = double.NaN;
            _clockMoved = false;
            _runStartSeqId = -1;
        }

        public double AdvanceRenderClock(bool frozen)
        {
            double num = SongPosition();
            bool editor=EditorPlaying();
            if(editor && (!_editorWasRunning || num < _previousRaw-.025))
                ResetRenderClock();
            _editorWasRunning=editor;
            if (!frozen && !double.IsNaN(_frozenAt))
            {
                _frozenAt = double.NaN;
                _displayTimeValid = false;
            }
            if (frozen && double.IsNaN(_frozenAt))
            {
                _frozenAt = num;
            }
            if (double.IsNaN(_frozenAt))
            {
                _displayTime = num;
                _displayTimeValid = true;
            }
            if (num < 0.0)
            {
                _clockMoved = false;
            }
            else if (!double.IsNaN(_previousRaw) && Math.Abs(num - _previousRaw) > 1E-06)
            {
                _clockMoved = true;
            }
            _previousRaw = num;
            if (!_displayTimeValid)
            {
                return num;
            }
            return _displayTime;
        }

        private void Build(IList floors, bool log)
        {
            _notes.Clear();
            _firstHitTime = 0.0;
            _lastHitTime = 0.0;
            _cleared.Clear();
            _generation++;
            ResetRenderClock();

            int count = floors.Count;
            double[] entryTimes = new double[count];
            int[] seqIds = new int[count];
            for (int i = 0; i < count; i++)
            {
                object obj = floors[i];
                if (obj != null)
                {
                    entryTimes[i] = ((_floorEntryTime != null) ? ToDouble(_floorEntryTime.GetValue(obj)) : 0.0);
                    seqIds[i] = ((_floorSeqId != null) ? ((int)ToDouble(_floorSeqId.GetValue(obj))) : i);
                }
            }

            for (int j = 0; j < count; j++)
            {
                object obj2 = floors[j];
                if (obj2 == null)
                {
                    continue;
                }
                Note item = default(Note);
                item.HitTime = entryTimes[j];
                item.SeqId = seqIds[j];
                item.Floor = obj2;
                item.MidSpin = IsMidSpin(obj2);
                item.GridAngle = double.NaN;
                item.BeatPos = double.NaN;
                item.BeatStep = double.NaN;
                double entryAngle = ((_floorEntryAngle != null) ? ToDouble(_floorEntryAngle.GetValue(obj2)) : 0.0);
                item.Direction = ((entryAngle == 0.0) ? 1 : 0);
                item.HoldBeats = -1.0;
                if (_floorHoldLength != null)
                {
                    double holdLen = ToDouble(_floorHoldLength.GetValue(obj2));
                    if (holdLen >= 0.0)
                    {
                        item.HoldBeats = holdLen * 2.0;
                    }
                }
                _notes.Add(item);
            }

            // 折叠中旋（MidSpin）双砖块为单次击打
            int flaggedMidSpins = 0;
            for (int k = 0; k < _notes.Count; k++)
            {
                if (_notes[k].MidSpin)
                {
                    flaggedMidSpins++;
                }
            }
            int folded = 0;
            int keptTwoPresses = 0;
            for (int idx = _notes.Count - 1; idx > 0; idx--)
            {
                Note note = _notes[idx];
                Note prev = _notes[idx - 1];
                if (note.MidSpin || prev.MidSpin)
                {
                    double dt = note.HitTime - prev.HitTime;
                    if (Math.Abs(dt) >= 0.001)
                    {
                        keptTwoPresses++;
                    }
                    else
                    {
                        prev.MidSpin = false;
                        note.MidSpin = false;
                        prev.GridAngle = AngleOf(note.Floor);
                        _notes[idx - 1] = prev;
                        _notes.RemoveAt(idx);
                        folded++;
                    }
                }
            }
            if (flaggedMidSpins > 0 && log)
            {
                Plugin.Log(string.Format("chart midspins: {0} flagged, {1} folded, {2} kept", flaggedMidSpins, folded, keptTwoPresses));
            }

            if (_notes.Count > 0)
            {
                _firstHitTime = _notes[0].HitTime;
                _lastHitTime = _notes[_notes.Count - 1].HitTime;
            }
            _diagnostic = string.Format("chart read: {0} notes, {1:F3}s..{2:F3}s", _notes.Count, _firstHitTime, _lastHitTime);

            _tileBpm = new double[_notes.Count];
            _tileBpmKnown = 0;
            ComputeBeatsAndLocalBpm(log);

            int holdCount = 0;
            for (int m = 0; m + 1 < _notes.Count; m++)
            {
                Note n = _notes[m];
                if (!(n.HoldBeats < 0.0))
                {
                    double dur = _notes[m + 1].HitTime - n.HitTime;
                    if (dur > 0.0)
                    {
                        n.HoldSeconds = dur;
                        _notes[m] = n;
                        holdCount++;
                    }
                }
            }
            if (holdCount > 0 && log)
            {
                Plugin.Log("chart holds: " + holdCount + " tiles with holdLength >= 0");
            }
            if (log)
            {
                Plugin.Log(_diagnostic);
            }
        }

        private void ComputeBeatsAndLocalBpm(bool log)
        {
            _beatLines.Clear();
            int count = _notes.Count;
            if (count == 0)
            {
                return;
            }
            double[] angles = new double[count];
            double[] rawEntryBeats = new double[count];
            double[] rawAngleLengths = new double[count];
            int increasingBeats = 0;
            int validAngleLens = 0;
            bool angleLenRadians = true;

            for (int i = 0; i < count; i++)
            {
                object fl = _notes[i].Floor;
                angles[i] = (double.IsNaN(_notes[i].GridAngle) ? AngleOf(fl) : _notes[i].GridAngle);
                rawEntryBeats[i] = ReadDouble(fl, _floorEntryBeat);
                rawAngleLengths[i] = ReadDouble(fl, _floorAngleLength);
                if (!double.IsNaN(rawAngleLengths[i]) && rawAngleLengths[i] > 1E-05)
                {
                    validAngleLens++;
                    if (Math.Abs(rawAngleLengths[i]) > 6.5) angleLenRadians = false;
                }
                if (i > 0 && !double.IsNaN(rawEntryBeats[i]) && !double.IsNaN(rawEntryBeats[i - 1])
                    && rawEntryBeats[i] > rawEntryBeats[i - 1] + 1E-05)
                {
                    increasingBeats++;
                }
            }

            bool useNativeEntryBeat = (count >= 3 && increasingBeats >= (count - 1) * 0.55);
            bool useNativeAngleLen = (!useNativeEntryBeat && count >= 3 && validAngleLens >= count * 0.55);

            bool radians = true;
            for (int j = 0; j < count; j++)
            {
                if (!double.IsNaN(angles[j]) && Math.Abs(angles[j]) > 6.5)
                {
                    radians = false;
                    break;
                }
            }

            double fallbackBpm = LevelBpm();
            if (fallbackBpm <= 0.0) fallbackBpm = TrueBpm();
            if (fallbackBpm <= 0.0) fallbackBpm = 120.0;

            double trueBpm = TrueBpm();
            double lastKnownTileBpm = 0.0;
            double lastDerivedLocalBpm = fallbackBpm;
            double accumBeats = (useNativeEntryBeat && !double.IsNaN(rawEntryBeats[0])) ? rawEntryBeats[0] : 0.0;

            for (int k = 0; k < count; k++)
            {
                double hitTime = _notes[k].HitTime;
                double nextHitTime = ((k + 1 < count) ? _notes[k + 1].HitTime : hitTime);
                double dt = nextHitTime - hitTime;

                double degCur = ToDegrees(angles[k], radians);
                double degNext = ((k + 1 < count) ? ToDegrees(angles[k + 1], radians) : degCur);
                double turnBeats = ((double.IsNaN(degCur) || double.IsNaN(degNext)) ? 1.0 : (TurnDegrees(degCur, degNext) / 180.0));
                if (turnBeats < 0.0001) turnBeats = 1.0;

                // 优先使用游戏引擎已完整解算 Twirl/变速/暂停砖的原生拍数
                double exactBeats = turnBeats;
                if (useNativeEntryBeat && k + 1 < count && !double.IsNaN(rawEntryBeats[k]) && !double.IsNaN(rawEntryBeats[k + 1]))
                {
                    double db = rawEntryBeats[k + 1] - rawEntryBeats[k];
                    if (db > 0.0001 && db <= 64.0) exactBeats = db;
                }
                else if (useNativeAngleLen && !double.IsNaN(rawAngleLengths[k]) && rawAngleLengths[k] > 1E-05)
                {
                    double ab = angleLenRadians ? (rawAngleLengths[k] / Math.PI) : (rawAngleLengths[k] / 180.0);
                    if (ab > 0.0001 && ab <= 16.0) exactBeats = ab;
                }

                // 根据精确拍数与真实时间差反推该砖块处的真实单拍 BPM（精确跟随兔子/蜗牛变速）
                if (dt > 0.0005 && exactBeats >= 0.02 && exactBeats <= 16.0)
                {
                    double derived = exactBeats * 60.0 / dt;
                    if (derived >= 10.0 && derived <= 20000.0)
                    {
                        lastDerivedLocalBpm = derived;
                    }
                }

                double sampledBpm = ((_tileBpm.Length == count) ? _tileBpm[k] : 0.0);
                if (sampledBpm > 0.0)
                {
                    lastKnownTileBpm = sampledBpm;
                }
                else
                {
                    sampledBpm = ((lastKnownTileBpm > 0.0) ? lastKnownTileBpm : trueBpm);
                }

                double beats;
                if (useNativeEntryBeat || useNativeAngleLen)
                {
                    beats = exactBeats;
                }
                else if (sampledBpm > 0.0 && dt > 1E-09)
                {
                    beats = dt * sampledBpm / 60.0;
                }
                else
                {
                    beats = turnBeats;
                }
                if (beats < 0.0001)
                {
                    beats = 0.0001;
                }

                double curBeatPos = (useNativeEntryBeat && !double.IsNaN(rawEntryBeats[k])) ? rawEntryBeats[k] : accumBeats;

                Note value = _notes[k];
                value.Beats = beats;
                value.BeatPos = curBeatPos;
                value.BeatStep = beats;
                value.LocalBpm = (useNativeEntryBeat || useNativeAngleLen) ? lastDerivedLocalBpm : ((sampledBpm > 0.0) ? sampledBpm : lastDerivedLocalBpm);
                _notes[k] = value;

                if (_beatLines.Count < 20000)
                {
                    for (int l = (int)Math.Ceiling(curBeatPos - 1E-09); (double)l < curBeatPos + beats - 1E-09; l++)
                    {
                        BeatLine item = default(BeatLine);
                        item.Time = hitTime + ((double)l - curBeatPos) / beats * (nextHitTime - hitTime);
                        item.Beat = l;
                        _beatLines.Add(item);
                    }
                }
                accumBeats = curBeatPos + beats;
            }
            if (log && count >= 3)
            {
                Plugin.Log(string.Format("chart beats: source={0}, sample=[{1:F2}, {2:F2}, {3:F2}]",
                    useNativeEntryBeat ? "nativeEntryBeat" : (useNativeAngleLen ? "nativeAngleLen" : "derived"),
                    _notes[0].BeatPos, _notes[1].BeatPos, _notes[2].BeatPos));
            }
        }

        private double AngleOf(object floor)
        {
            if (floor == null || _floorEntryAngle == null)
            {
                return double.NaN;
            }
            try
            {
                return ToDouble(_floorEntryAngle.GetValue(floor));
            }
            catch
            {
                return double.NaN;
            }
        }

        private static double ToDegrees(double angle, bool radians)
        {
            if (double.IsNaN(angle))
            {
                return double.NaN;
            }
            if (!radians)
            {
                return angle;
            }
            return angle * (180.0 / Math.PI);
        }

        private static double TurnDegrees(double a1, double a2)
        {
            return Standardize(Standardize(a1 - 180.0) - a2);
        }

        private static double Standardize(double angle)
        {
            angle %= 360.0;
            if (angle <= 0.0)
            {
                angle += 360.0;
            }
            return angle;
        }

        public double TrueBpm()
        {
            double num = ReadConductorBpm();
            if (num <= 0.0)
            {
                return 0.0;
            }
            return num * SongPitch() * PlanetSpeed();
        }

        public double ConductorBpm()
        {
            return ReadConductorBpm();
        }

        private double ReadConductorBpm()
        {
            object obj = ReadStatic(_conductorInstance);
            if (obj == null || _conductorBpm == null)
            {
                return 0.0;
            }
            try
            {
                return ToDouble(_conductorBpm.GetValue(obj));
            }
            catch
            {
                return 0.0;
            }
        }

        internal double SongPitch()
        {
            object obj = ReadStatic(_conductorInstance);
            if (obj == null || _conductorSong == null)
            {
                return 1.0;
            }
            try
            {
                object value = _conductorSong.GetValue(obj);
                if (value == null)
                {
                    return 1.0;
                }
                if (_songPitch == null)
                {
                    _songPitch = value.GetType().GetProperty("pitch", Any);
                }
                if (_songPitch == null)
                {
                    return 1.0;
                }
                double num = ToDouble(_songPitch.GetValue(value, null));
                return (num > 0.0) ? num : 1.0;
            }
            catch
            {
                return 1.0;
            }
        }

        private double PlanetSpeed()
        {
            object obj = ReadStatic(_ctrlInstance);
            if (obj == null)
            {
                return 1.0;
            }
            if (_ctrlPlayerOne != null && _planetSystem != null)
            {
                try
                {
                    object value = _ctrlPlayerOne.GetValue(obj);
                    object obj2 = ((value == null) ? null : _planetSystem.GetValue(value));
                    if (obj2 != null)
                    {
                        object v = ((_planetSystemSpeedProp != null) ? _planetSystemSpeedProp.GetValue(obj2, null)
                            : ((_planetSystemSpeedField != null) ? _planetSystemSpeedField.GetValue(obj2) : null));
                        double num = ToDouble(v);
                        if (num > 0.0)
                        {
                            return num;
                        }
                    }
                }
                catch
                {
                }
            }
            if (_ctrlSpeed != null)
            {
                try
                {
                    double num2 = ToDouble(_ctrlSpeed.GetValue(obj));
                    if (num2 > 0.0)
                    {
                        return num2;
                    }
                }
                catch
                {
                }
            }
            return 1.0;
        }

        public void SampleBeatTempo(double now)
        {
            if (_notes.Count == 0 || _tileBpm.Length != _notes.Count)
            {
                return;
            }
            double num = TrueBpm();
            if (num <= 0.0)
            {
                return;
            }
            int num2 = NoteAt(now);
            if (num2 >= 0 && _tileBpm[num2] != num)
            {
                if (_tileBpm[num2] <= 0.0)
                {
                    _tileBpmKnown++;
                }
                _tileBpm[num2] = num;
                ComputeBeatsAndLocalBpm(log: false);
            }
        }

        private int NoteAt(double now)
        {
            int low = 0;
            int high = _notes.Count - 1;
            int result = -1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (_notes[mid].HitTime <= now)
                {
                    result = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }
            return result;
        }

        public double LevelBpm()
        {
            if (_lmBpm == null)
            {
                return 0.0;
            }
            try
            {
                object v = (_lmBpm.IsStatic ? _lmBpm.GetValue(null) : _lmBpm.GetValue(ReadStatic(_lmInstance)));
                return ToDouble(v);
            }
            catch
            {
                return 0.0;
            }
        }

        public int CurrentSeqId()
        {
            object obj = ReadStatic(_ctrlInstance);
            if (obj == null || _ctrlCurrentSeqId == null)
            {
                return -1;
            }
            try
            {
                return Convert.ToInt32(_ctrlCurrentSeqId.GetValue(obj));
            }
            catch
            {
                return -1;
            }
        }

        private static object ReadStatic(PropertyInfo p)
        {
            if (p == null) return null;
            try { return p.GetValue(null, null); }
            catch { return null; }
        }

        private static object ReadStatic(FieldInfo f)
        {
            if (f == null) return null;
            try { return f.GetValue(null); }
            catch { return null; }
        }

        private bool IsMidSpin(object floor)
        {
            if (floor == null || _floorMidSpin == null) return false;
            try
            {
                object value = _floorMidSpin.GetValue(floor);
                return value is bool && (bool)value;
            }
            catch
            {
                return false;
            }
        }

        private static double ToDouble(object v)
        {
            if (v == null) return 0.0;
            if (v is double) return (double)v;
            if (v is float) return (float)v;
            if (v is int) return (int)v;
            if (v is long) return (long)v;
            try { return Convert.ToDouble(v); }
            catch { return 0.0; }
        }
    }
}
