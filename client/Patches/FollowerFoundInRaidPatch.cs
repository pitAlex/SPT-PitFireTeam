using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using pitTeam.Modules;
using SPTushonka.Reflection.Patching;

namespace pitTeam.Patches
{
    /// <summary>Saved/carried follower inventories already have their own item provenance.</summary>
    internal sealed class FollowerFoundInRaidPatch : ModulePatch
    {
        // SPT 4.x exposed the client side "PMC looted this raid" rewrite as
        // SPT.Custom.CustomAI.PmcFoundInRaidEquipment.ConfigurePMCFindInRaidStatus(BotOwner).
        // SPT 5.0 dropped that class entirely, so the exemption has to bind to whatever the
        // running build exposes and stay dormant - instead of aborting the whole plugin load -
        // when no equivalent exists.
        private static readonly string[] CandidateTypeNames =
        {
            "SPT.Custom.CustomAI.PmcFoundInRaidEquipment",
            "SPTushonka.Custom.CustomAI.PmcFoundInRaidEquipment",
        };

        private const string TargetMethodName = "ConfigurePMCFindInRaidStatus";

        protected override MethodBase GetTargetMethod()
        {
            foreach (string typeName in CandidateTypeNames)
            {
                MethodBase found = ResolveTarget(AccessTools.TypeByName(typeName));
                if (found != null) return found;
            }

            // SPT keeps moving this helper between releases, so look it up in the SPT
            // assemblies instead of pinning one exact type name.
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string assemblyName = assembly.GetName().Name;
                if (assemblyName == null) continue;
                if (!assemblyName.StartsWith("SPT", StringComparison.OrdinalIgnoreCase) &&
                    !assemblyName.Contains("Custom")) continue;

                foreach (Type type in SafeGetTypes(assembly))
                {
                    if (type == null) continue;
                    MethodBase found = ResolveTarget(type);
                    if (found != null) return found;
                }
            }

            return null;
        }

        private static MethodBase ResolveTarget(Type type)
        {
            if (type == null) return null;
            return AccessTools.Method(type, TargetMethodName, new[] { typeof(BotOwner) });
        }

        private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types ?? Array.Empty<Type>();
            }
            catch
            {
                types = Array.Empty<Type>();
            }

            return types.Where(type => type != null)!;
        }

        [PatchPrefix]
        private static bool Prefix(BotOwner __0)
        {
            // ShallBeFollower is set before native activation, before the follower component
            // exists. Transit uses that same admission and must keep its carried loot flags.
            if (__0?.Profile?.Inventory?.Equipment == null || !BossPlayers.IsFollower(__0)) return true;

            // SPT normally rewrites worn equipment and container contents to imitate a PMC
            // who has looted this raid. Preserve our incoming flags, including nested cargo.
            // Keep SPT's independent dogtag rule without changing the inventory tree.
            var dogtag = __0.Profile.Inventory.Equipment.GetSlot(EquipmentSlot.Dogtag)?.ContainedItem;
            if (dogtag != null) dogtag.SpawnedInSession = true;
            return false;
        }
    }
}
