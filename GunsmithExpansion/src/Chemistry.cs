namespace GunsmithExpansion
{
    internal static class Chemistry
    {
        // Legacy liquid id used only to clear old container data.
        internal const string NitroId = "gse_nitrocellulose";
        internal const int SolventAlcoholPercent = 60;
        internal const int SolventUseMl = 25;

        private static int Part(GameItem container, string liquidId)
        {
            return container.GetTagReadonly(Liquid.GetCurrentPartFromId(liquidId)).GetInt();
        }

        // A liquid container with enough alcohol to clean with.
        internal static bool IsSolvent(GameItem item)
        {
            if (item == null || !item.IsTag("LIQUID_CONTAINER_TAG"))
                return false;
            int total = WaterHelper.GetTotalVolume(item);
            int alcohol = Part(item, Liquid.LIQUID_ALCOHOL);
            return alcohol >= SolventUseMl * 1000 && total > 0 && alcohol * 100L >= total * (long)SolventAlcoholPercent;
        }

        internal static void UseSolvent(GameItem item)
        {
            WaterHelper.RemoveMl(item, SolventUseMl);
        }

        internal static GameItem FindOwnedSolvent(GameItem except)
        {
            if (EmporiumEntry.Instance == null)
                return null;
            foreach (GameItem item in EmporiumEntry.Instance.GetAllOwnedItems(false, true))
            {
                if (item != null && item != except && IsSolvent(item))
                    return item;
            }
            return null;
        }
    }
}
