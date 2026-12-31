using System;
using System.Text;
using HarmonyLib;
using RPG.Control;
using RPG.UI.HUD;

namespace CKFHardMode;

internal static partial class WarningCones
{
    // Independent of the capped first-render summaries. Log transitions and
    // actual sweep decisions, never a line per update or per sampled point.
    private static long updateNumber, nextScan;
    private static IntPtr activeMerc;
    private static string phase;

    private static void CacheLog(string message)
    {
        try
        {
            Plugin.Log.LogInfo($"WarningCones.Cache update={updateNumber} room={warmRoom:X} " +
                $"merc={activeMerc:X} phase={phase} {message}");
        }
        catch (Exception) { } // A diagnostic must never switch off rendering.
    }

    private static void Planning(string state, PlayerController player = null)
    {
        var id = player?.Pointer ?? IntPtr.Zero;
        if (activeMerc == id && phase == state) return;
        var old = activeMerc;
        activeMerc = id;
        phase = state;
        string name = "-";
        if (player)
            try { name = player.UnitDisplayName(); }
            catch (Exception) { name = "(unreadable)"; }
        CacheLog($"event=planning previousMerc={old:X} name='{name}'");
    }

    // These mark handler calls only. A transition can also arrive through
    // another path, so track planning and actual owner changes independently.
    private static void TraceButtons(Harmony harmony)
    {
        Attach("DelayButtonHandler", nameof(AfterDelay));
        Attach("YieldButtonHandler", nameof(AfterYield));
        void Attach(string name, string hook)
        {
            try
            {
                var method = AccessTools.DeclaredMethod(typeof(TeamButtonBar), name, Type.EmptyTypes);
                if (method == null) { CacheLog($"event=hook method={name} missing"); return; }
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(WarningCones), hook));
                CacheLog($"event=hook method={name} installed");
            }
            catch (Exception ex) { CacheLog($"event=hook method={name} failed={ex.Message}"); }
        }
    }

    private static void AfterDelay() => CacheLog("event=button handler=DelayButtonHandler");
    private static void AfterYield() => CacheLog("event=button handler=YieldButtonHandler");

    private sealed partial class Preview
    {
        private long scan;
        private string label;
        private string retryReason;

        private void Trace(string action, string detail)
        {
            if (label == null)
            {
                try { label = device == null ? source.UnitDisplayName() : device.GetDeviceName(); }
                catch (Exception) { label = "(unreadable)"; }
            }
            CacheLog($"event={action} scan={scan} type={view.Type} source={view.Source:X} " +
                $"name='{label}' floor={floor?.Pointer ?? IntPtr.Zero:X} owner={selectedPlayer:X} " +
                $"background={Background} {detail}");
        }

        // Use the same comparisons for the decision and the diagnostic.
        // Only allocate the change list when at least one field differs.
        private string Changes(View next, Move inputs)
        {
            StringBuilder text = null;
            void Changed<T>(string field, T before, T after)
            {
                (text ??= new StringBuilder()).Append(field).Append('=').Append(before)
                    .Append("->").Append(after).Append(' ');
            }
            void Check<T>(string field, T before, T after) where T : IEquatable<T>
            {
                if (!before.Equals(after)) Changed(field, before, after);
            }
            var old = view.Move;
            if (old != inputs)
            {
                Check("room", old.Room, inputs.Room);
                Check("visible", old.Visible, inputs.Visible);
                Check("ignoreWatch", old.IgnoreWatch, inputs.IgnoreWatch);
                Check("floorMask", old.FloorMask, inputs.FloorMask);
                Check("sightMask", old.SightMask, inputs.SightMask);
                Check("directPosture", old.DirectPosture, inputs.DirectPosture);
                Check("obstacles", old.Obstacles, inputs.Obstacles);
                Check("invisible", old.Invisible, inputs.Invisible);
                Check("invisibleEffect", old.InvisibleEffect, inputs.InvisibleEffect);
                Check("disguise", old.Disguise, inputs.Disguise);
                Check("bioTheft", old.BioTheft, inputs.BioTheft);
                Check("agent", old.Agent, inputs.Agent);
                Check("areas", old.Areas, inputs.Areas);
                if (text == null) Changed("movement", old, inputs);
            }
            Check("source", view.Source, next.Source);
            if (view.Type != next.Type) Changed("type", view.Type, next.Type);
            Check("angle", view.AngleDegrees, next.AngleDegrees);
            Check("range", view.Range, next.Range);
            Check("inner", view.Inner, next.Inner);
            Check("ringWidth", view.RingWidth, next.RingWidth);
            Check("edgeWidth", view.EdgeWidth, next.EdgeWidth);
            Check("sideAngle", view.SideAngle, next.SideAngle);
            Check("sightDistance", view.SightDistance, next.SightDistance);
            Check("observerAngle", view.ObserverAngle, next.ObserverAngle);
            Check("detectDistance", view.DetectDistance, next.DetectDistance);
            if (!(MathF.Abs(next.ObserverHeight - view.ObserverHeight) < .005f))
                Changed("observerHeight", view.ObserverHeight, next.ObserverHeight);
            if (!(MathF.Abs(next.Origin.X - view.Origin.X) < .005f &&
                  MathF.Abs(next.Origin.Y - view.Origin.Y) < .005f &&
                  MathF.Abs(next.Origin.Z - view.Origin.Z) < .005f))
                Changed("origin", view.Origin, next.Origin);
            if (!(MathF.Abs(MathF.IEEERemainder(next.YawRadians - view.YawRadians, 2 * MathF.PI)) < .0005f))
                Changed("yawRadians", view.YawRadians, next.YawRadians);
            return text?.ToString();
        }
    }
}
