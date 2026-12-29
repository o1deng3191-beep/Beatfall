using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;

namespace LaneReaderV2
{
    /// <summary>
    /// 运行时静默接管器：在不修改原版 Mods\LaneReader 任何磁盘文件的前提下，
    /// 当 LaneReaderV2 处于启用状态时，自动停止原版 LaneReader 的后台绘制与钩子，彻底消除 4K+6K/8K 双层重影。
    /// </summary>
    internal static class LegacySuppressor
    {
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static float _nextScanTime;
        private static bool _suppressedLogged;

        internal static void SuppressIfActive()
        {
            if (Time.unscaledTime < _nextScanTime)
            {
                return;
            }
            _nextScanTime = Time.unscaledTime + 1.0f;

            try
            {
                // 1. 销毁原版创建的后台常驻绘制对象 LaneReader_OverlayDriver
                GameObject legacyGo = GameObject.Find("LaneReader_OverlayDriver");
                if (legacyGo != null)
                {
                    UnityEngine.Object.Destroy(legacyGo);
                    LogOnce("legacy suppressor: destroyed duplicate 'LaneReader_OverlayDriver' GameObject");
                }

                // 2. 通过反射将原版 LaneReader.Plugin._hidden 置为 true 并卸载其 Harmony 补丁
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm.GetName().Name != "LaneReader")
                    {
                        continue;
                    }
                    Type legacyPlugin = asm.GetType("LaneReader.Plugin", throwOnError: false);
                    if (legacyPlugin != null)
                    {
                        FieldInfo hiddenField = legacyPlugin.GetField("_hidden", AnyStatic);
                        if (hiddenField != null && hiddenField.FieldType == typeof(bool))
                        {
                            bool curHidden = (bool)hiddenField.GetValue(null);
                            if (!curHidden)
                            {
                                hiddenField.SetValue(null, true);
                                LogOnce("legacy suppressor: muted original LaneReader.Plugin overlay in memory");
                            }
                        }

                        FieldInfo harmonyField = legacyPlugin.GetField("Harmony", AnyStatic);
                        if (harmonyField != null)
                        {
                            Harmony legacyHarmony = harmonyField.GetValue(null) as Harmony;
                            if (legacyHarmony != null)
                            {
                                legacyHarmony.UnpatchAll("com.local.lanereader");
                                harmonyField.SetValue(null, null);
                                LogOnce("legacy suppressor: unpatched duplicate 'com.local.lanereader' hooks");
                            }
                        }
                    }
                }

                // 3. 同步更新 UMM 面板状态，避免原版继续跑日志轮询
                UnityModManager.ModEntry origEntry = UnityModManager.FindMod("LaneReader");
                if (origEntry != null && origEntry.Active)
                {
                    origEntry.Active = false;
                }
            }
            catch
            {
            }
        }

        private static void LogOnce(string msg)
        {
            if (!_suppressedLogged)
            {
                _suppressedLogged = true;
            }
            Plugin.Log(msg);
        }
    }
}
