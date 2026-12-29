using UnityEngine;

namespace LaneReaderV2
{
    /// <summary>
    /// 支持 4K / 6K / 8K 八槽位渐变层次的主题预设系统。
    /// </summary>
    internal static class Themes
    {
        internal static readonly string[] Names = new string[7]
        {
            "经典 冰蓝烈焰（多指层次）",
            "亮底黑线",
            "霓虹 紫青",
            "黄金 黑底",
            "多轨彩虹",
            "极简 纯白",
            "纯黑底 经典白线"
        };

        internal static void Apply(Settings s, int index)
        {
            if (s == null) return;
            s.EnsureEightSlotArrays();
            s.Theme = index;
            s.BackgroundEnabled = false;
            switch ((index % Names.Length + Names.Length) % Names.Length)
            {
                case 0:
                    Classic(s);
                    break;
                case 1:
                    LightLevel(s);
                    break;
                case 2:
                    Neon(s);
                    break;
                case 3:
                    Gold(s);
                    break;
                case 4:
                    Rainbow(s);
                    break;
                case 5:
                    Minimal(s);
                    break;
                default:
                    BlackOpaque(s);
                    break;
            }
        }

        private static void Classic(Settings s)
        {
            Lines(s, new Color(1f, 1f, 1f, 1f));
            s.LaneEdgeColour = new Color(1f, 1f, 1f, 0.28f);
            s.LaneSeparate = false;
            s.NoteSeparate = true;
            s.NoteColours = Settings.DefaultClassicNotes8(1f);
            s.HoldColours = Settings.DefaultClassicNotes8(0.45f);
            s.NoteColour = s.NoteColours[3];
            s.NoteEdgeColour = new Color(1f, 1f, 1f, 1f);
        }

        private static void LightLevel(Settings s)
        {
            Lines(s, new Color(0f, 0f, 0f, 1f));
            s.LaneEdgeColour = new Color(0f, 0f, 0f, 0.35f);
            s.LaneSeparate = false;
            s.NoteSeparate = true;
            SetHandGradient(s.NoteColours, new Color(0.05f, 0.38f, 0.88f, 1f), new Color(0.88f, 0.26f, 0.05f, 1f));
            s.NoteColour = s.NoteColours[3];
            s.NoteEdgeColour = new Color(0f, 0f, 0f, 1f);
        }

        private static void Neon(Settings s)
        {
            Lines(s, new Color(0.55f, 1f, 1f, 1f));
            s.LaneColour = new Color(0.25f, 0.05f, 0.45f, 1f);
            s.LaneEdgeColour = new Color(0.7f, 0.2f, 1f, 0.9f);
            s.LaneSeparate = false;
            s.NoteSeparate = true;
            SetHandGradient(s.NoteColours, new Color(0.35f, 1f, 0.95f, 1f), new Color(1f, 0.25f, 0.85f, 1f));
            s.NoteColour = s.NoteColours[3];
            s.NoteEdgeColour = new Color(1f, 1f, 1f, 0.9f);
        }

        private static void Gold(Settings s)
        {
            Lines(s, new Color(1f, 0.85f, 0.35f, 1f));
            s.LaneColour = new Color(0.08f, 0.06f, 0.02f, 1f);
            s.LaneEdgeColour = new Color(1f, 0.78f, 0.25f, 0.55f);
            s.LaneSeparate = false;
            s.NoteSeparate = true;
            SetHandGradient(s.NoteColours, new Color(1f, 0.86f, 0.35f, 1f), new Color(1f, 0.55f, 0.1f, 1f));
            s.NoteColour = s.NoteColours[3];
            s.NoteEdgeColour = new Color(0.35f, 0.22f, 0f, 1f);
        }

        private static void Rainbow(Settings s)
        {
            Lines(s, new Color(1f, 1f, 1f, 1f));
            s.LaneColour = new Color(1f, 1f, 1f, 1f);
            s.LaneEdgeColour = new Color(1f, 1f, 1f, 0.28f);
            s.LaneSeparate = true;
            s.LaneColours = new Color[8]
            {
                new Color(0.50f, 0.14f, 0.35f, 1f),
                new Color(0.55f, 0.18f, 0.18f, 1f),
                new Color(0.55f, 0.35f, 0.14f, 1f),
                new Color(0.52f, 0.48f, 0.14f, 1f),
                new Color(0.18f, 0.52f, 0.26f, 1f),
                new Color(0.14f, 0.46f, 0.52f, 1f),
                new Color(0.20f, 0.32f, 0.58f, 1f),
                new Color(0.38f, 0.20f, 0.56f, 1f)
            };
            s.NoteSeparate = true;
            s.NoteColours = new Color[8]
            {
                new Color(1.00f, 0.38f, 0.72f, 1f),
                new Color(1.00f, 0.45f, 0.45f, 1f),
                new Color(1.00f, 0.68f, 0.35f, 1f),
                new Color(1.00f, 0.90f, 0.38f, 1f),
                new Color(0.45f, 0.96f, 0.58f, 1f),
                new Color(0.38f, 0.90f, 0.96f, 1f),
                new Color(0.48f, 0.68f, 1.00f, 1f),
                new Color(0.75f, 0.50f, 1.00f, 1f)
            };
            s.NoteColour = s.NoteColours[3];
            s.NoteEdgeColour = new Color(1f, 1f, 1f, 1f);
        }

        private static void Minimal(Settings s)
        {
            Lines(s, new Color(1f, 1f, 1f, 1f));
            s.LaneColour = new Color(0.62f, 0.62f, 0.62f, 1f);
            s.LaneEdgeColour = new Color(1f, 1f, 1f, 1f);
            s.LaneSeparate = false;
            s.NoteSeparate = false;
            s.NoteColour = new Color(1f, 1f, 1f, 1f);
            s.NoteEdgeColour = new Color(1f, 1f, 1f, 1f);
            s.LaneOpacity = 0.04f;
            s.BeatLineAlpha = 0.1f;
        }

        private static void BlackOpaque(Settings s)
        {
            Classic(s);
            s.BackgroundEnabled = true;
            s.BackgroundColour = new Color(0f, 0f, 0f, 1f);
        }

        private static void Lines(Settings s, Color line)
        {
            s.JudgeLineColour = new Color(line.r, line.g, line.b, 0.85f);
            s.JudgeBoxColour = new Color(line.r, line.g, line.b, 0.22f);
            s.CenterDividerColour = new Color(line.r, line.g, line.b, 0.35f);
            s.BeatLineColour = new Color(line.r, line.g, line.b, 1f);
            s.BarLineColour = new Color(line.r, line.g, line.b, 1f);
            s.LabelColour = new Color(line.r, line.g, line.b, 0.75f);
            s.FpsColour = new Color(line.r, line.g, line.b, 0.7f);
            s.LaneColour = new Color(line.r, line.g, line.b, 1f);
        }

        private static void SetHandGradient(Color[] lanes, Color leftCore, Color rightCore)
        {
            if (lanes == null || lanes.Length < 8) return;
            lanes[3] = leftCore;
            lanes[2] = Settings.TintOuter(leftCore, 0.94f);
            lanes[1] = Settings.TintOuter(leftCore, 0.84f);
            lanes[0] = Settings.TintOuter(leftCore, 0.74f);

            lanes[4] = rightCore;
            lanes[5] = Settings.TintOuter(rightCore, 0.94f);
            lanes[6] = Settings.TintOuter(rightCore, 0.84f);
            lanes[7] = Settings.TintOuter(rightCore, 0.74f);
        }
    }
}
