using System;
using System.Collections.Generic;

namespace F5ForceSave
{
    internal static class SaveDetails
    {
        internal sealed class Record
        {
            public int State = -1;     // PlayerStore.StoreState: CLOSED 0, OPEN 1, MORNING 2
            public int Waiting = -1;   // waiting customers while open
            public int WentOut = -1;   // after closing: 1 gone out that night, 0 not
        }

        internal static Record Make(PlayerStore store, StoreStation station, int waiting)
        {
            var record = new Record { State = (int)store.storeState };
            if (store.storeState == PlayerStore.StoreState.OPEN)
                record.Waiting = Math.Max(0, waiting);
            if (store.storeState == PlayerStore.StoreState.CLOSED)
                record.WentOut = store.lastAfterhourOutingDay == station.dayCounter ? 1 : 0;
            return record;
        }

        internal static string Format(Record record)
        {
            var parts = new List<string> { Text.DetailState(record.State) };
            if (record.State == (int)PlayerStore.StoreState.OPEN && record.Waiting >= 0)
                parts.Add(Text.DetailWaiting(record.Waiting));
            if (record.State == (int)PlayerStore.StoreState.CLOSED && record.WentOut >= 0)
                parts.Add(Text.DetailWentOut(record.WentOut == 1));
            return string.Join(" · ", parts.ToArray());
        }
    }
}
