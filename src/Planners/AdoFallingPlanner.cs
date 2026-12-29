using System;
using System.Collections.Generic;

namespace LaneReaderV2
{
    /// <summary>
    /// AdoFalling 流式窗口排键算法（扩展支持 4K / 6K / 8K）：
    /// 间隔大于等于窗口时左右手食指交替；小于窗口时沿全部轨道顺次流式滚动。
    /// </summary>
    public static class AdoFallingPlanner
    {
        public struct Result
        {
            public int Rolls;
            public int Taps;
            public int[] LaneUse;
            public double WindowMs;
        }

        public static Result Assign(IList<Note> notes, double windowMs, int laneCount)
        {
            int lanes = KeyLayout.NormalizeLaneCount(laneCount);
            int half = lanes / 2;
            int tapLeft = half - 1;
            int tapRight = half;

            Result result = default(Result);
            result.LaneUse = new int[lanes];
            if (notes == null || notes.Count == 0)
            {
                return result;
            }

            double winSec = windowMs / 1000.0;
            if (double.IsNaN(winSec) || double.IsInfinity(winSec) || winSec <= 0.0001)
            {
                winSec = 0.18;
            }
            result.WindowMs = winSec * 1000.0;

            int curLane = tapLeft;
            int dir = 1;
            bool inRoll = false;

            for (int i = 0; i < notes.Count; i++)
            {
                if (i > 0)
                {
                    double dt = notes[i].HitTime - notes[i - 1].HitTime;
                    if (dt < winSec - 1E-09)
                    {
                        if (!inRoll)
                        {
                            dir = -dir;
                        }
                        curLane = (curLane + dir + lanes) % lanes;
                        inRoll = true;
                        result.Rolls++;
                    }
                    else
                    {
                        curLane = (curLane == tapRight) ? tapLeft : tapRight;
                        inRoll = false;
                        result.Taps++;
                    }
                }
                Note value = notes[i];
                value.Lane = curLane;
                notes[i] = value;
                result.LaneUse[curLane]++;
            }
            return result;
        }
    }
}
