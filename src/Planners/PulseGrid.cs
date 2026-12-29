using System;
using System.Collections.Generic;
namespace LaneReaderV2 {
    // Recognize the 2:10 pickup and the surrounding straight pulse. The same
    // 24 subdivisions express its 3+2 and 3+3 passages.
    // No song names, brick indices, song offsets or global merge-window change.
    internal static class PulseGrid {
        const int Half = 12, Short = 2, Sweep = 4;
        const int Pair = 1 | (1<<Short), Flick = 1 | (1<<Sweep);
        const int Straight = 1 | (1<<Half), Accent = Pair | (1<<Half);
        const int Both = Pair | (Pair<<Half), DoubleFlick = Flick | (Flick<<Half);
        const int Four = Straight | (Straight<<6);
        const int Five = Four | (1<<3), Six = Five | (1<<15), Eight = Four | (Four<<3);
        struct Cell {public int start, mask, beat;}
        static List<Cell> Read(IList<Note> n,double[] t,Settings c,int lanes){
            if(n.Count<32 || n[0].HoldSeconds>0 || !c.DownshiftLowKey || !c.BeatPriority || c.FingeringPreset==1)return null;
            double pulse=t[3]-t[1];
            if(!(pulse>=.082 && pulse<=.100) || pulse+.0001<60.0/c.TwoKeyAltMaxBpm ||
               Math.Abs(t[2]-t[1]-pulse/6)>.0003)return null;
            // Quantize only for recognition, with per-step tolerance for game floats.
            // Reject the whole candidate before touching a note if a cell is unknown.
            var cells=new List<Cell>();
            int tick=0, accents=0;
            for(int i=1;i<n.Count;i++){
                if(n[i].MidSpin || n[i].HoldSeconds>0 || double.IsNaN(t[i]) || double.IsInfinity(t[i]))return null;
                if(i>1){
                    double dt=t[i]-t[i-1];
                    int step=(int)Math.Round(dt*Half/pulse);
                    if(step<=0 || step>192 || Math.Abs(dt-step*pulse/Half)>.00035+step*.00002)return null;
                    tick+=step;
                }
                int beat=tick/24;
                if(cells.Count==0 || cells[cells.Count-1].beat!=beat)
                    cells.Add(new Cell{start=i,beat=beat});
                int last=cells.Count-1;
                Cell cell=cells[last];cell.mask|=1<<(tick%24);cells[last]=cell;
            }
            foreach(Cell x in cells){
                switch(x.mask){
                    case Accent: accents++;break;
                    case 1: case (1<<Half): case Straight: case Pair: case Both:
                    case Flick: case DoubleFlick: case Four: break;
                    case Five: case Six: case Eight: if(lanes<6)return null;break;
                    default:return null;
                }
            }
            return accents>=4?cells:null;
        }
        // Match all 42 strokes before choosing the player's four 3+2 and two
        // 3+3 groups. The remaining ten are two 3+2s, so there is no orphan
        // index tap or leftover pinky at the join.
        static bool Transition(List<Cell> cells,int i){
            if(i+7>=cells.Count)return false;
            for(int j=0;j<8;j++)
                if(cells[i+j].beat!=cells[i].beat+j || cells[i+j].mask!=(j<6?Five:Six))return false;
            return true;
        }
        sealed class Writer {
            readonly IList<Note> notes;
            readonly double[] times;
            readonly Settings cfg;
            readonly int lanes;
            public int merged, fives, sixes, transitions;
            public Writer(IList<Note> n,double[] t,int l,Settings c){notes=n;times=t;lanes=l;cfg=c;}
            public void Hand(int start,bool main,int size,bool swap=false,bool chord=false){
                bool right=main==cfg.DominantRight;
                bool join=chord && cfg.MergeRollMs>0 && times[start+1]-times[start]<=cfg.MergeRollMs*.001+.00001;
                for(int k=0;k<size;k++){
                    int slot=swap && k<2 ? 2-k : k+1;
                    if(cfg.OuterRoll)slot=size+1-slot;
                    var x=notes[start+k];
                    x.Lane=KeyLayout.SlotToLane(right,slot,lanes);
                    if(join && k==1){x.HitTime=times[start];merged++;}
                    notes[start+k]=x;
                }
            }
            public int Cycle(int start,bool six,bool swap=false){
                Hand(start,true,3,swap);Hand(start+3,false,six?3:2);
                if(six)sixes++;else fives++;
                return start+(six?6:5);
            }
        }
        public static string TryPlan(IList<Note> n,double[] t,int lanes,Settings c,out int merged){
            merged=0;
            var cells=Read(n,t,c,lanes);
            if(cells==null)return null;
            var w=new Writer(n,t,lanes,c);
            bool singleMain=true;
            for(int i=0;i<cells.Count;i++){
                Cell x=cells[i];int j=x.start;
                if(i==0 || x.beat>cells[i-1].beat+1)singleMain=true;
                if(x.mask==Five && Transition(cells,i)){
                    for(int k=0;k<8;k++)j=w.Cycle(j,k==4 || k==5,k==2);
                    i+=7;w.transitions++;singleMain=true;continue;
                }
                switch(x.mask){
                    case 1: w.Hand(j,singleMain,1);singleMain=!singleMain;continue;
                    case (1<<Half): w.Hand(j,false,1);break;
                    case Straight: w.Hand(j,true,1);w.Hand(j+1,false,1);break;
                    case Accent: case Pair: case Both:
                        w.Hand(j,true,2,false,true);
                        if(x.mask==Accent)w.Hand(j+2,false,1);
                        if(x.mask==Both)w.Hand(j+2,false,2,false,true);
                        if(x.mask==Pair){singleMain=false;continue;}
                        break;
                    case Flick: case DoubleFlick:
                        w.Hand(j,true,2);
                        if(x.mask==DoubleFlick)w.Hand(j+2,false,2);
                        else {singleMain=false;continue;}
                        break;
                    case Four: w.Hand(j,true,2);w.Hand(j+2,false,2);break;
                    case Five: case Six: w.Cycle(j,x.mask==Six);break;
                    case Eight:
                        int end=i+1;
                        while(end<cells.Count && cells[end].mask==Eight && cells[end].beat==cells[end-1].beat+1)end++;
                        int total=8*(end-i);
                        int size=lanes==8?4:3;
                        for(int k=0;k<total;k+=size)w.Hand(j+k,(k/size)%2==0,Math.Min(size,total-k));
                        i=end-1;break;
                }
                singleMain=true;
            }
            merged=w.merged;
            return "v3.6.1 "+lanes+"K | 双押 "+merged+" | 3+2 "+w.fives+" | 3+3 "+w.sixes+" | 连段 "+w.transitions;
        }
    }
}
