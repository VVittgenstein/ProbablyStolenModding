using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;

namespace GunsmithExpansion
{
    // VGE 0.7.3 reads the window owner's identifier in GunModUI.SpecOf.
    // Directory.Create assigns it only after the gun factory returns.
    [HarmonyPatch(typeof(Mounting), nameof(Mounting.SetUpSlots))]
    internal static class VanillaGunCreationCompat
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var attach = AccessTools.DeclaredMethod(typeof(GameInventory), nameof(GameInventory.AddParent));
            var hide = AccessTools.DeclaredMethod(typeof(GameSlotInventory), nameof(GameSlotInventory.Hide));
            foreach (var op in instructions)
            {
                if (op.Calls(attach))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(op).MoveBlocksFrom(op);
                    yield return CodeInstruction.Call(typeof(VanillaGunCreationCompat), nameof(Attach));
                }
                else if (op.Calls(hide))
                {
                    yield return CodeInstruction.Call(typeof(VanillaGunCreationCompat), nameof(Finish))
                        .MoveLabelsFrom(op).MoveBlocksFrom(op);
                }
                else yield return op;
            }
        }

        private static bool Attach(GameSlotInventory slot, GraphNodeStorage parent, GameItem gun)
        {
            // Hide validates the slot and then walks its rendering parents. While
            // detached it can size and deactivate the slot without laying out the gun.
            if (string.IsNullOrEmpty(gun.identifier) && !GunsmithMod.VanillaReplaceOnlyMode &&
                ModHelper.IsModRunning("vanilla_gun_expansion"))
                slot.Hide();
            return slot.AddParent(parent);
        }

        private static void Finish(GameSlotInventory slot)
        {
            // Fresh slots are visible unless Attach already hid this one.
            if (!slot.isHidden) slot.Hide();
        }
    }
}
