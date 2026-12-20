using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace F5ForceSave
{
    internal class SlotCommit
    {
        private readonly PlayerStore store;
        internal readonly int RequestedSlot;
        internal SavePreviewData ExpectedPreview;
        [ThreadStatic] internal static SlotCommit Recording;
        internal int Slot { get; private set; } = -1;
        internal bool Failed;
        internal bool Confirmed { get { return Slot >= 0 && !Failed; } }

        internal SlotCommit(PlayerStore store)
        {
            this.store = store;
            RequestedSlot = store.saveSlotId;
        }

        internal void Record(PlayerStore instance, int slot)
        {
            if (!ReferenceEquals(instance, store) || slot < 0) return;
            if (Slot >= 0 && Slot != slot) Failed = true;
            Slot = slot;
        }

        internal bool CommittedFor(PlayerStore instance, int slot)
        {
            return ReferenceEquals(store, instance) && Confirmed && Slot == slot;
        }

        internal void RecordDetails(SaveDetails.Record details)
        {
            var previous = Recording;
            Recording = this;
            try { QuickHistory.RecordLatest(Slot, details); }
            finally { Recording = previous; }
        }
    }

    internal sealed class SlotKeys
    {
        private readonly PlayerStore store;
        private readonly bool hadDictionary;
        private readonly List<string> keys = new List<string>();
        private readonly Dictionary<string, string> present = new Dictionary<string, string>();

        internal SlotKeys(PlayerStore store, string owner, string[] names)
        {
            this.store = store;
            hadDictionary = store.modData != null;
            Capture(owner, names);
        }

        internal void Capture(string owner, string[] names)
        {
            foreach (string name in names)
            {
                string key = owner + ":" + name;
                keys.Add(key);
                if (store.modData != null && store.modData.TryGetValue(key, out string value))
                    present.Add(key, value);
            }
        }

        internal void Clear()
        {
            var data = store.modData;
            if (data != null)
                foreach (string key in keys) data.Remove(key);
        }

        internal void Restore()
        {
            var data = store.modData;
            foreach (string key in keys)
            {
                if (present.TryGetValue(key, out string value))
                {
                    if (data == null) data = store.ModData();
                    data[key] = value;
                }
                else data?.Remove(key);
            }
            if (!hadDictionary && data != null && data.Count == 0) store.modData = null;
        }
    }

    [HarmonyPatch(typeof(PlayerStore), "WriteSlotFile")]
    internal static class WriteSlotFilePatch
    {
        internal sealed class WriteFrame
        {
            internal PlayerStore Store;
            internal WriteFrame Previous;
            internal int Slot = -1;
            internal ES3Settings Settings;
            internal string TargetPath;
            internal bool Flushing, BackupCommitted, Saved, Returned;
        }

        [ThreadStatic] private static WriteFrame current;

        private static void Prefix(PlayerStore __instance, bool __runOriginal, out WriteFrame __state)
        {
            __state = null;
            if (__runOriginal) current = __state = new WriteFrame { Store = __instance, Previous = current };
        }

        private static int SelectSlot(int slot, PlayerStore store)
        {
            var frame = current;
            if (frame != null && ReferenceEquals(frame.Store, store))
            {
                frame.Slot = slot;
            }
            return slot;
        }

        private static ES3Settings ObserveSettings(ES3Settings settings, PlayerStore store)
        {
            var frame = current;
            if (frame != null && ReferenceEquals(frame.Store, store) && frame.Slot >= 0 &&
                settings != null && settings.location == ES3.Location.File && !string.IsNullOrEmpty(settings.path))
            {
                frame.Settings = settings;
                frame.TargetPath = settings.FullPath;
            }
            return settings;
        }

        private static void BeginFlush(PlayerStore store)
        {
            var frame = current;
            if (frame == null || !ReferenceEquals(frame.Store, store)) return;
            frame.Flushing = frame.Settings != null && frame.Slot == store.saveSlotId;
            frame.BackupCommitted = false;
        }

        internal static WriteFrame Committing(ES3Settings settings)
        {
            var frame = current;
            return frame != null && frame.Flushing && ReferenceEquals(settings, frame.Settings) &&
                settings.location == ES3.Location.File && !string.IsNullOrEmpty(settings.path) &&
                string.Equals(frame.TargetPath, settings.FullPath, StringComparison.Ordinal) ? frame : null;
        }

        private static void EndFlush(PlayerStore store)
        {
            var frame = current;
            if (frame == null || !ReferenceEquals(frame.Store, store)) return;
            frame.Saved = frame.Flushing && frame.BackupCommitted && frame.Slot == store.saveSlotId;
            frame.Flushing = false;
        }

        private static bool SlotPath(CodeInstruction op)
        {
            return op.opcode == OpCodes.Call && op.operand is MethodInfo m && m.DeclaringType == typeof(SaveFiles) &&
                m.Name == nameof(SaveFiles.Slot) && m.ReturnType == typeof(string) &&
                m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int);
        }

        private static bool WriterCreate(CodeInstruction op)
        {
            if (op.opcode != OpCodes.Call || !(op.operand is MethodInfo method)) return false;
            var args = method.GetParameters();
            return method.DeclaringType == typeof(ES3Writer) && method.Name == nameof(ES3Writer.Create)
                && method.IsStatic && method.IsPublic && !method.IsGenericMethod && method.ReturnType == typeof(ES3Writer)
                && args.Length == 1 && args[0].ParameterType == typeof(ES3Settings);
        }

        private static bool WriterSave(CodeInstruction op)
        {
            return op.opcode == OpCodes.Callvirt && op.operand is MethodInfo method
                && method.DeclaringType == typeof(ES3Writer) && method.Name == nameof(ES3Writer.Save)
                && !method.IsStatic && method.IsPublic && !method.IsGenericMethod && method.ReturnType == typeof(void)
                && method.GetParameters().Length == 0;
        }

        private static void Before(List<CodeInstruction> code, int index, MethodInfo callback)
        {
            var instance = new CodeInstruction(OpCodes.Ldarg_0);
            instance.MoveLabelsFrom(code[index]);
            code.InsertRange(index, new[] { instance, new CodeInstruction(OpCodes.Call, callback) });
        }

        [HarmonyPriority(Priority.Last)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int open = code.FindIndex(SlotPath);
            int create = code.FindIndex(WriterCreate);
            int flush = code.FindIndex(WriterSave);
            if (open < 0 || create <= open || flush <= create || code.FindLastIndex(SlotPath) != open ||
                code.FindLastIndex(WriterCreate) != create || code.FindLastIndex(WriterSave) != flush ||
                code[open].blocks.Count != 0 || code[create].blocks.Count != 0 || code[flush].blocks.Count != 0) return code;
            code.InsertRange(flush + 1, new[] { new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, new Action<PlayerStore>(EndFlush).Method) });
            Before(code, flush, new Action<PlayerStore>(BeginFlush).Method);
            Before(code, create, new Func<ES3Settings, PlayerStore, ES3Settings>(ObserveSettings).Method);
            Before(code, open, new Func<int, PlayerStore, int>(SelectSlot).Method);
            return code;
        }

        private static void Postfix(bool __runOriginal, WriteFrame __state)
        {
            if (__state != null) __state.Returned = __runOriginal;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(WriteFrame __state, bool __runOriginal, Exception __exception)
        {
            if (__state == null || !ReferenceEquals(current, __state)) return;
            try
            {
                if (__exception == null && __runOriginal && __state.Returned && __state.Saved)
                {
                    ExitSave.ObserveWrite(__state.Store, __state.Slot);
                    var writing = QuickSave.Writing;
                    if (writing != null && QuickHistory.Handles()) writing.Record(__state.Store, __state.Slot);
                }
            }
            finally { current = __state.Previous; }
        }
    }

    [HarmonyPatch(typeof(ES3Internal.ES3IO), nameof(ES3Internal.ES3IO.CommitBackup))]
    internal static class SlotBackupCommitPatch
    {
        internal struct CommitState
        {
            internal WriteSlotFilePatch.WriteFrame Frame;
            internal bool Returned;
        }

        private static void Prefix(ES3Settings __0, bool __runOriginal, out CommitState __state)
        {
            __state = default;
            if (__runOriginal) __state.Frame = WriteSlotFilePatch.Committing(__0);
        }

        private static void Postfix(bool __runOriginal, ref CommitState __state)
        {
            __state.Returned = __runOriginal;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(ES3Settings __0, CommitState __state, bool __runOriginal, Exception __exception)
        {
            if (__state.Frame != null && __state.Returned && __runOriginal && __exception == null &&
                ReferenceEquals(__state.Frame, WriteSlotFilePatch.Committing(__0)))
                __state.Frame.BackupCommitted = true;
        }
    }
}
