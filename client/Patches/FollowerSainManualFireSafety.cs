using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using EFT;
using HarmonyLib;
using pitTeam.Modules;
using pitTeam.Utils;
using UnityEngine;

namespace pitTeam.Patches
{
    // General manual-fire compatibility covers every follower action, without an addon dependency.
    internal static class FollowerSainManualFireSafety
    {
        private static object _suppressReason;
        private static Func<BotOwner, object> _getManual;
        private static Func<object, Vector3> _manualTarget;
        private static Func<object, bool> _manualActive;
        private static Func<object, bool> _manualSuppressing;
        private static Action<object> _stopManual;
        private static Action<object> _stopSuppression;

        internal static bool TryGetManualTarget(BotOwner owner, out Vector3 target, out bool suppression)
        {
            target = Vector3.zero;
            suppression = false;
            try
            {
                object manual = owner == null ? null : _getManual?.Invoke(owner);
                if (manual == null || !_manualActive(manual)) return false;
                target = _manualTarget(manual);
                suppression = _manualSuppressing(manual);
                return true;
            }
            catch { return false; } // Optional state failure must not disable Core's muzzle check.
        }

        internal static void StopManualFire(BotOwner owner)
        {
            object manual = owner == null ? null : _getManual?.Invoke(owner);
            if (manual != null && _manualActive(manual)) _stopManual(manual);
        }

    }
}
