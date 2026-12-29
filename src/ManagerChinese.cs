using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityModManagerNet;

namespace LaneReaderV2 {
    // Translate UI copies only. UMM uses its original English tab names as dispatch keys.
    internal static class ManagerChinese {
        static readonly string[] Tabs = {"模组","日志","设置"};
        static readonly Dictionary<string,string> Words = new Dictionary<string,string>{
            {"Name","名称"},{"Version","版本"},{"Requirements","依赖"},{"On/Off","开关"},{"Status","状态"},
            {"Filter:","筛选"},{"Close","关闭"},{"Save","保存"},{"Mod Manager","模组管理器"},
            {"Reload","重载"},{"Options","选项"},{"Home page","主页"},{"Available update","可更新"},
            {"Active","已启用"},{"Inactive","未启用"},{"Need restart","需重启"},{"Errors","错误"},
            {"[CTRL + LClick]","[Ctrl + 左键]"},{"Drag window","拖动窗口"},{"Hotkey (default Ctrl+F10)","快捷键（默认 Ctrl+F10）"},
            {"UMM Hotkey","管理器快捷键"},{"Check updates","检查更新"},{"Show this window on startup","启动时显示此窗口"},
            {"Window size","窗口大小"},{"Width","宽度"},{"Height","高度"},{"Apply","应用"},{"UI","界面"},
            {"Font","字体"},{"Scale","缩放"},{"Mods Hotkeys","模组快捷键"},{"Hotkey","快捷键"},
            {"(Outdated)</color>","(版本过旧)</color>"},{"(Inactive)</color>","(未启用)</color>"},{"(Missing)</color>","(缺失)</color>"}
        };
        static bool Enabled { get {return Plugin.Cfg!=null && Plugin.Cfg.Language=="zh";} }
        static string[] TabText(string[] v) {
            return Enabled && v!=null && v.Length==3 && v[0]=="Mods" && v[1]=="Logs" && v[2]=="Settings" ? Tabs : v;
        }
        static string Text(string value) {
            if(!Enabled || string.IsNullOrEmpty(value)) return value;
            string k=value.Trim(), s;
            return Words.TryGetValue(k,out s) ? value.Replace(k,s) : value;
        }
        static IEnumerable<CodeInstruction> Translate(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) {
            var tabs=AccessTools.Method(typeof(ManagerChinese),nameof(TabText));
            var text=AccessTools.Method(typeof(ManagerChinese),nameof(Text));
            var code=new List<CodeInstruction>(instructions);
            for(int i=0;i<code.Count;i++) {
                var ins=code[i];
                yield return ins;
                var field=ins.operand as FieldInfo;
                if(ins.opcode==OpCodes.Ldfld && field!=null) {
                    // Only the toolbar takes translated labels. DrawTab indexes the original
                    // English array to dispatch pages. Never translate those IDs or lengths.
                    if(__originalMethod.Name=="WindowFunction" && field.Name=="tabs" &&
                       field.FieldType==typeof(string[]) && i+1<code.Count &&
                       code[i+1].opcode==OpCodes.Ldsfld && (code[i+1].operand as FieldInfo)?.Name=="button")
                        yield return new CodeInstruction(OpCodes.Call,tabs);
                    if(field.Name=="name" && field.FieldType==typeof(string) && field.DeclaringType.Name=="Column")
                        yield return new CodeInstruction(OpCodes.Call,text);
                } else if(ins.opcode==OpCodes.Ldstr && Words.ContainsKey(((string)ins.operand).Trim()))
                    yield return new CodeInstruction(OpCodes.Call,text);
            }
        }
        static void TweakText(ref string __result) {
            if(Enabled && __result=="Restrict Gameplay") __result="限制游玩按键";
        }
        internal static void Install(Harmony h) {
            var ui=typeof(UnityModManager).GetNestedType("UI",BindingFlags.NonPublic|BindingFlags.Public);
            if(ui!=null) foreach(var name in new[]{"WindowFunction","DrawTab"}) {
                var m=AccessTools.Method(ui,name);
                if(m!=null) h.Patch(m,transpiler:new HarmonyMethod(typeof(ManagerChinese),nameof(Translate)));
            }
            var tweak=AccessTools.TypeByName("AdofaiTweaks.Core.TweakStrings");
            if(tweak!=null){
                var get=AccessTools.Method(tweak,"Get",new[]{typeof(string),typeof(object[])});
                if(get!=null && get.ReturnType==typeof(string))
                    h.Patch(get,postfix:new HarmonyMethod(typeof(ManagerChinese),nameof(TweakText)));
            }
        }
    }
}
