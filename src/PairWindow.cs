using System;
namespace LaneReaderV2
{
    public static partial class Plugin
    {
        private static int _addedPairs;
        private static bool NormalPairSpeed()
        {
            return Math.Abs(Chart.SongPitch()-1.0)<=.001 && Math.Abs(GCS.currentSpeedTrial-1f)<=.001;
        }
        private static double PairWindow(Note note)
        {
            scrFloor floor = note.Floor as scrFloor;
            double bpm = note.LocalBpm;
            if (floor == null || !(bpm>0) || !(floor.marginScale>0)) return 0;
            // Only used at normal playback speed. A half-pair must fit inside
            // the counted window on both floors, not necessarily inside Pure.
            return scrMisc.GetAdjustedAngleBoundaryInDeg(GCS.difficulty,bpm,1.0,floor.marginScale).Counted/(3.0*bpm);
        }
    }
}
