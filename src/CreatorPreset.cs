using System;
using UnityEngine;

namespace LaneReaderV2
{
    public static partial class Plugin
    {
        // Frozen from the player profile. Never read the mutable Settings.json
        // to restore a preset, and never share the arrays with a prior config.
        private const string CreatorJson=@"{
    ""Enabled"": true,
    ""ToggleKey"": 291,
    ""ConfigVersion"": 7,
    ""KeyMode"": 0,
    ""CycleKeyModeHotkey"": 290,
    ""DownshiftLowKey"": true,
    ""SingleTapMaxBpm"": 360.0,
    ""SingleHandChordMaxBpm"": 360.0,
    ""TwoKeyAltMaxBpm"": 720.0,
    ""FourKeyRollMaxBpm"": 1400.0,
    ""SixKeyRollMaxBpm"": 2000.0,
    ""AutoMinOverloads"": 3,
    ""AutoScaleLaneWidth"": false,
    ""CenterGapExtraPx"": 10.14893627166748,
    ""ShowCenterDivider"": false,
    ""HandSplitFollowTempo"": true,
    ""CustomLabels4K"": ""3 R O -"",
    ""CustomLabels6K"": ""2 3 R O - ="",
    ""CustomLabels8K"": ""1 2 3 R O - = Back"",
    ""ShowLanes"": true,
    ""ShowJudgeLine"": true,
    ""ShowNotes"": true,
    ""ShowKeyLabels"": true,
    ""ShowJudgeBoxes"": true,
    ""ShowHitEffects"": true,
    ""SwapJudgeBackground"": true,
    ""FlashJudgeOnHit"": true,
    ""JudgePulseMs"": 72.0,
    ""HitPanelX"": 0.875,
    ""HitPanelY"": 0.9110000133514404,
    ""ShowHitCombo"": true,
    ""ShowHitAccuracy"": true,
    ""ShowNoteBorder"": true,
    ""NoteBorderPx"": 2.0,
    ""NoteImageEnabled"": false,
    ""NoteImagePath"": ""note.png"",
    ""NoteImageKeepAspect"": true,
    ""HoldImageEnabled"": false,
    ""HoldImagePath"": ""hold.png"",
    ""HoldImageRepeatBeats"": 1.0,
    ""RotationDegrees"": 0.0,
    ""BackgroundEnabled"": false,
    ""BackgroundColour"": {
        ""r"": 0.0,
        ""g"": 0.0,
        ""b"": 0.0,
        ""a"": 0.5
    },
    ""NoteSpeedPxPerSec"": 1400.0,
    ""NoteHeightPx"": 29.5744686126709,
    ""LaneWidthPx"": 110.0,
    ""LaneGapPx"": 8.0,
    ""JudgeLineY"": 0.23319149017333985,
    ""JudgeLineFullWidth"": true,
    ""JudgeLineWidthPercent"": 100.0,
    ""LaneLengthPx"": 1620.0,
    ""OffsetXPx"": 0.0,
    ""LaneOpacity"": 0.0,
    ""LaneEdgePx"": 3.0,
    ""ShowFps"": false,
    ""ShowBeatLines"": true,
    ""BeatsPerBar"": 4,
    ""BeatPhaseBeats"": 0.0,
    ""BeatLineAlpha"": 0.18000000715255738,
    ""BeatLineThicknessPx"": 1.0,
    ""BarLineThicknessPx"": 3.0,
    ""BeatLineFullWidth"": true,
    ""LaneColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 1.0
    },
    ""LaneSeparate"": false,
    ""LaneColours"": [
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        }
    ],
    ""LaneEdgeColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.2800000011920929
    },
    ""LaneEdgeSeparate"": false,
    ""LaneEdgeColours"": [
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 0.2800000011920929
        }
    ],
    ""NoteColour"": {
        ""r"": 0.4000000059604645,
        ""g"": 0.699999988079071,
        ""b"": 1.0,
        ""a"": 1.0
    },
    ""NoteSeparate"": true,
    ""NoteColours"": [
        {
            ""r"": 0.30399999022483828,
            ""g"": 0.5320000052452087,
            ""b"": 0.843999981880188,
            ""a"": 1.0
        },
        {
            ""r"": 0.35199999809265139,
            ""g"": 0.6159999966621399,
            ""b"": 0.921999990940094,
            ""a"": 1.0
        },
        {
            ""r"": 0.4000000059604645,
            ""g"": 0.699999988079071,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 0.4000000059604645,
            ""g"": 0.699999988079071,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 0.6200000047683716,
            ""b"": 0.25,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 0.6200000047683716,
            ""b"": 0.25,
            ""a"": 1.0
        },
        {
            ""r"": 0.8799999952316284,
            ""g"": 0.5455999970436096,
            ""b"": 0.2304999977350235,
            ""a"": 1.0
        },
        {
            ""r"": 0.7599999904632568,
            ""g"": 0.47119998931884768,
            ""b"": 0.210999995470047,
            ""a"": 1.0
        }
    ],
    ""NoteEdgeColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 1.0
    },
    ""NoteEdgeSeparate"": false,
    ""NoteEdgeColours"": [
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        },
        {
            ""r"": 1.0,
            ""g"": 1.0,
            ""b"": 1.0,
            ""a"": 1.0
        }
    ],
    ""JudgeLineColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.8500000238418579
    },
    ""JudgeBoxColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.2199999988079071
    },
    ""CenterDividerColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.3499999940395355
    },
    ""BeatLineColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 1.0
    },
    ""BarLineColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 1.0
    },
    ""LabelColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.75
    },
    ""FpsColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.699999988079071
    },
    ""HoldColour"": {
        ""r"": 1.0,
        ""g"": 1.0,
        ""b"": 1.0,
        ""a"": 0.44999998807907107
    },
    ""HoldSeparate"": false,
    ""HoldColours"": [
        {
            ""r"": 0.30399999022483828,
            ""g"": 0.5320000052452087,
            ""b"": 0.843999981880188,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 0.35199999809265139,
            ""g"": 0.6159999966621399,
            ""b"": 0.921999990940094,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 0.4000000059604645,
            ""g"": 0.699999988079071,
            ""b"": 1.0,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 0.4000000059604645,
            ""g"": 0.699999988079071,
            ""b"": 1.0,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 1.0,
            ""g"": 0.6200000047683716,
            ""b"": 0.25,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 1.0,
            ""g"": 0.6200000047683716,
            ""b"": 0.25,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 0.8799999952316284,
            ""g"": 0.5455999970436096,
            ""b"": 0.2304999977350235,
            ""a"": 0.44999998807907107
        },
        {
            ""r"": 0.7599999904632568,
            ""g"": 0.47119998931884768,
            ""b"": 0.210999995470047,
            ""a"": 0.44999998807907107
        }
    ],
    ""HoldWidthFraction"": 0.3499999940395355,
    ""Theme"": 0,
    ""ThreeDLanes"": true,
    ""ThreeDStrength"": 1.0,
    ""FunFly"": true,
    ""FunFlyAmplitudePx"": 6.0,
    ""FunFlySpeed"": 1.5575531721115113,
    ""FunSpin"": false,
    ""FunSpinSpeed"": 30.0,
    ""FunPetals"": false,
    ""SmoothFalling"": false,
    ""SmoothGhosts"": 8,
    ""SmoothTrailMs"": 40.0,
    ""SmoothStrength"": 0.44999998807907107,
    ""FrameBlendEnabled"": false,
    ""FrameBlendAlpha"": 0.3499999940395355,
    ""FrameBlendOffset"": 1.0,
    ""HoldSupport"": true,
    ""TimeOffsetSeconds"": 0.0,
    ""RollWindowMs"": 180.0,
    ""FingeringMode"": 3,
    ""MaxHardResistBpm"": 720.0,
    ""ResetMs"": 170.0,
    ""MergeRollMs"": 16.0,
    ""OuterRoll"": false,
    ""DominantRight"": true,
    ""BeatPriority"": true,
    ""FingeringPreset"": 0,
    ""TripletStyle"": 0,
    ""GallopStyle"": 0,
    ""Language"": ""zh"",
    ""DebugLog"": true
}";
        private static Settings beforeCreator;
        private static void UseCreatorPreset(bool restore)
        {
            try{
                Settings next=restore?beforeCreator:JsonUtility.FromJson<Settings>(CreatorJson);
                if(next==null)return;
                if(!restore){
                    // The snapshot predates this switch. Keep the current
                    // optional inversion preference when reapplying the preset.
                    next.PlannerRevision=Cfg.PlannerRevision;
                    next.ConfigVersion=Cfg.ConfigVersion;
                    next.SweepDirection=Cfg.SweepDirection;
                    next.StageVisuals=Cfg.StageVisuals;
                    next.InkWash=Cfg.InkWash;
                    next.LaneKeyFlash=Cfg.LaneKeyFlash;
                    next.LaneFlashAmount=Cfg.LaneFlashAmount;
                    next.LaneFlashMs=Cfg.LaneFlashMs;
                    next.ImpactStrength=Cfg.ImpactStrength;
                    next.ScoreZoom=Cfg.ScoreZoom;
                    next.RhythmPairMode=Cfg.RhythmPairMode;
                    next.InvertFallingNotes=Cfg.InvertFallingNotes;
                    next.InvertedNoteOpacity=Cfg.InvertedNoteOpacity;
                }
                next.EnsureEightSlotArrays();
                if(restore)beforeCreator=null;
                else if(beforeCreator==null)beforeCreator=Cfg;
                Cfg=next;
                L10n.Use(Cfg.Language);
                GUI.FocusControl(null);
                _typed.Clear();
                _hidden=false;
                _planFingerprint="";
                ShowToast(restore?"已撤销同款配置":"已套用 UP主同款配置");
            }catch(Exception e){Logger.Log("preset error: "+e.Message);}
        }
    }
}
