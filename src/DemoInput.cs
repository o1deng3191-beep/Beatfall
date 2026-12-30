using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace LaneReaderV2 {
    // Explicit, editor-only demonstration. Never starts with the game or in normal play.
    internal sealed class DemoWindowsKeys {
        [StructLayout(LayoutKind.Sequential)] struct Keyboard {
            internal ushort Vk, Scan;
            internal uint Flags, Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)] struct Mouse {
            internal int X,Y;
            internal uint Data,Flags,Time;
            internal UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Explicit)] struct Payload {
            [FieldOffset(0)] internal Keyboard Key;
            [FieldOffset(0)] internal Mouse Mouse;
        }
        [StructLayout(LayoutKind.Sequential)] struct NativeInput {
            internal uint Type;
            internal Payload Data;
        }
        [DllImport("user32.dll", SetLastError=true)] static extern uint SendInput(uint count, NativeInput[] inputs, int size);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint key,uint mode);
        readonly uint pid=(uint)Process.GetCurrentProcess().Id;
        readonly ushort[] vk=new ushort[8], scan=new ushort[8];
        readonly NativeInput[] packet=new NativeInput[16];
        readonly int[] bits=new int[16];
        readonly bool[] releases=new bool[16];
        int lanes, held;
        IntPtr window;
        internal static int InputSize {get{return Marshal.SizeOf(typeof(NativeInput));}}
        internal static ushort VirtualKey(KeyCode c) {
            if(c>=KeyCode.A && c<=KeyCode.Z)return (ushort)(0x41+(int)c-(int)KeyCode.A);
            if(c>=KeyCode.Alpha0 && c<=KeyCode.Alpha9)return (ushort)(0x30+(int)c-(int)KeyCode.Alpha0);
            switch(c){
                case KeyCode.Backspace:return 0x08;
                case KeyCode.Minus:return 0xBD;
                case KeyCode.Equals:return 0xBB;
                case KeyCode.LeftBracket:return 0xDB;
                case KeyCode.RightBracket:return 0xDD;
                case KeyCode.Semicolon:return 0xBA;
                case KeyCode.Quote:return 0xDE;
                case KeyCode.Comma:return 0xBC;
                case KeyCode.Period:return 0xBE;
                case KeyCode.Slash:return 0xBF;
                case KeyCode.Backslash:return 0xDC;
                case KeyCode.BackQuote:return 0xC0;
                default:return 0;
            }
        }
        static bool Down(int k){return (GetAsyncKeyState(k)&0x8000)!=0;}
        internal static bool Modifiers(){return Down(0x10)||Down(0x11)||Down(0x12)||Down(0x5B)||Down(0x5C);}
        internal bool Bind(KeyCode[] keys,int count,out string error) {
            error="";
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT){error="仅支持 Windows";return false;}
            window=GetForegroundWindow();uint owner;
            if(window==IntPtr.Zero || GetWindowThreadProcessId(window,out owner)==0 || owner!=pid){error="请先让游戏处于前台";return false;}
            var unique=new HashSet<ushort>();lanes=count;
            for(int k=0;k<count;k++){
                vk[k]=VirtualKey(keys[k]);
                if(vk[k]==0 || !unique.Add(vk[k])){error="键位不支持或重复";return false;}
                scan[k]=(ushort)MapVirtualKey(vk[k],0);
                if(scan[k]==0){error="无法映射键位";return false;}
                if(Down(vk[k])){error="请先松开所有演示键";return false;}
            }
            return true;
        }
        internal bool Foreground() {
            if(window==IntPtr.Zero || GetForegroundWindow()!=window)return false;
            uint owner;return GetWindowThreadProcessId(window,out owner)!=0 && owner==pid;
        }
        void Add(ref int n,int lane,bool release) {
            packet[n]=new NativeInput{Type=1,Data=new Payload{Key=new Keyboard{Scan=scan[lane],Flags=(uint)(8|(release?2:0))}}};
            bits[n]=1<<lane;releases[n]=release;n++;
        }
        bool Dispatch(int n) {
            if(n==0)return true;
            int sent=(int)SendInput((uint)n,packet,InputSize);
            for(int i=0;i<sent && i<n;i++){
                if(releases[i])held&=~bits[i];else held|=bits[i];
            }
            return sent==n;
        }
        internal bool Apply(int lift,int press) {
            if(!Foreground() || Modifiers())return false;
            if((press&~((1<<lanes)-1))!=0)return false;
            int n=0;
            for(int i=0;i<lanes;i++)if((lift&held&(1<<i))!=0)Add(ref n,i,true);
            for(int i=0;i<lanes;i++)if((press&(1<<i))!=0)Add(ref n,i,false);
            // Check focus again immediately before sending any new key-down.
            return Foreground() && Dispatch(n);
        }
        internal void Release() {
            // Key-up only, including on lost focus. No key-down can escape the game.
            if(held==0)return;
            for(int attempt=0;attempt<3 && held!=0;attempt++){
                int n=0;for(int i=0;i<lanes;i++)if((held&(1<<i))!=0)Add(ref n,i,true);
                Dispatch(n);
            }
            if(held!=0)throw new InvalidOperationException("SendInput key-up failed");
        }
    }

    public static partial class Plugin {
        static readonly DemoWindowsKeys demoKeys=new DemoWindowsKeys();
        static readonly DemoTiming demoTake=new DemoTiming();
        static readonly DemoCursor demoCursor=new DemoCursor();
        static bool demoArmed,demoRunning;
        static int demoFrame=-1,demoFloor,demoGeneration;
        static string demoPlan="",demoLabels="",demoStatus="未启用";
        static float demoJitter=3f,demoLead=0f,demoProgressAt;
        static double demoProgressTime;
        static float demoArmedAt;
        static bool demoWasPlaying;
        static void DemoMenu() {
            L("仅谱面编辑器试玩使用。F6 武装/停止，F7 或 Esc 急停。");
            L("演示宏状态："+demoStatus);
            Slider("演示按键微扰 (ms)",ref demoJitter,0f,8f,"F1");
            Slider("演示提前量 (ms)",ref demoLead,-20f,20f,"F1");
            if(Btn(demoArmed||demoRunning?"停止演示宏":"武装演示宏（一次）",GUILayout.Width(270f)))DemoToggle();
            L("选择起始砖后武装，关闭设置面板，再开始编辑器试玩。不要开启游戏自带自动播放。");
        }
        static void DemoToggle() {
            if(demoArmed||demoRunning){DemoStop("手动停止");return;}
            if(Cfg==null || !Cfg.Enabled || _hidden || !Chart.IsEditorAvailable || !Chart.Ready){
                demoStatus="只能在已加载谱面的编辑器内武装";ShowToast(demoStatus);return;
            }
            if(!Application.isFocused || Environment.OSVersion.Platform!=PlatformID.Win32NT){
                demoStatus="需要 Windows 游戏前台";ShowToast(demoStatus);return;
            }
            try{
                if(DemoWindowsKeys.Modifiers()){demoStatus="先松开修饰键";ShowToast(demoStatus);return;}
                var labels=new KeyCode[_activeLanes];
                for(int i=0;i<_activeLanes;i++)labels[i]=ParseFlashKey(KeyLayout.KeyLabel(i,_activeLanes,Cfg));
                string err;
                if(!demoKeys.Bind(labels,_activeLanes,out err)){demoStatus=err;ShowToast(err);return;}
                demoArmed=true;demoRunning=false;demoArmedAt=Time.realtimeSinceStartup;demoWasPlaying=Chart.EditorPlaying();
                demoStatus="已武装，等待编辑器试玩";ShowToast(demoStatus);
            }catch(Exception e){DemoStop("武装失败："+e.Message);}
        }
        internal static void DemoStop(string reason) {
            bool active=demoArmed||demoRunning;
            demoArmed=demoRunning=false;
            try{demoKeys.Release();}catch(Exception ex){if(Logger!=null)Logger.Log("demo release: "+ex.Message);reason+="（松键失败，请手动松键）";}
            if(active){demoStatus=reason;ShowToast("演示宏："+reason);if(Logger!=null)Logger.Log("demo stopped: "+reason);}
        }
        static void DemoControls() {
            if(demoFrame==Time.frameCount)return;
            demoFrame=Time.frameCount;
            if(Input.GetKeyDown(KeyCode.F7)||Input.GetKeyDown(KeyCode.Escape)){if(demoArmed||demoRunning)DemoStop("急停");return;}
            if(Input.GetKeyDown(KeyCode.F6) && Cfg.Key!=KeyCode.F6 && Cfg.ModeSwitchKey!=KeyCode.F6)DemoToggle();
            if((demoArmed||demoRunning) && (!Cfg.Enabled || _hidden || !Application.isFocused || !demoKeys.Foreground() || DemoWindowsKeys.Modifiers()))
                DemoStop("已失去游戏前台、关闭显示或按下修饰键");
        }
        static void DemoTick() {
            if(!demoArmed && !demoRunning)return;
            try {
                if(!Application.isFocused || !demoKeys.Foreground() || !Chart.IsEditorAvailable){DemoStop("已离开编辑器");return;}
                if(!Chart.EditorPlaying()){
                    if(demoRunning||demoWasPlaying)DemoStop("试玩已暂停或结束");
                    else if(Time.realtimeSinceStartup-demoArmedAt>120f)DemoStop("等待超时");
                    return;
                }
                if(!demoRunning && !Chart.TimelineLive())return;
                if(!Chart.SongRunning() || Chart.ClockFrozen){
                    if(demoRunning)DemoStop("歌曲停止");
                    return;
                }
                // Raw game times (not the merged display times of pseudo chords).
                // Keep the assigned lanes from the selected fingering revision.
                double now=Chart.SongPosition()+demoLead*.001;
                if(!demoRunning){
                    var labels=new KeyCode[_activeLanes];
                    for(int i=0;i<_activeLanes;i++)labels[i]=ParseFlashKey(KeyLayout.KeyLabel(i,_activeLanes,Cfg));
                    string err;
                    if(!demoKeys.Bind(labels,_activeLanes,out err)){DemoStop(err);return;}
                    if(_chartTimes==null || _chartTimes.Length!=Chart.Notes.Count){DemoStop("谱面时间轴尚未准备好");return;}
                    var notes=new List<Note>(Chart.Notes.Count);
                    for(int i=0;i<Chart.Notes.Count;i++){var n=Chart.Notes[i];n.HitTime=_chartTimes[i];notes.Add(n);}
                    Chart.NotePlayState(true);
                    demoFloor=Math.Max(0,Chart.RunStartSeqId);
                    demoTake.Build(notes,_activeLanes,true,Environment.TickCount,demoJitter);
                    demoCursor.Seek(demoTake,now,demoFloor,demoWasPlaying);
                    demoGeneration=Chart.Generation;demoPlan=_planFingerprint;demoLabels=Cfg.GetCustomLabels(_activeLanes);
                    demoProgressAt=Time.realtimeSinceStartup;demoProgressTime=now;
                    demoRunning=true;demoStatus="正在演示（"+_activeLanes+"K）";ShowToast(demoStatus);
                    if(Logger!=null)Logger.Log("demo started: "+_activeLanes+"K strokes="+demoTake.Count+" floor="+demoFloor);
                }
                if(Chart.Generation!=demoGeneration || _planFingerprint!=demoPlan || Cfg.GetCustomLabels(_activeLanes)!=demoLabels){
                    DemoStop("谱面、指法或键位改变");return;
                }
                if(Math.Abs(now-demoProgressTime)>.00001){demoProgressAt=Time.realtimeSinceStartup;demoProgressTime=now;}
                else if(Time.realtimeSinceStartup-demoProgressAt>.18f){DemoStop("歌曲时钟停滞");return;}
                int lift,press;
                if(!demoCursor.Step(demoTake,now,demoFloor,out lift,out press)){DemoStop("时间轴跳转或帧率不足");return;}
                if(!demoKeys.Apply(lift,press)){DemoStop("按键发送失败或前台改变");return;}
                if(demoCursor.Next>=demoTake.Count && demoCursor.DownMask==0)DemoStop("演示完成");
            } catch(Exception e){DemoStop(e.Message);}
        }
    }
}
