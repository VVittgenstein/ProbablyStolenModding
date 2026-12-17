namespace GunsmithExpansion
{
    // Legacy order and cabinet classification. Slot layout is defined by HostDef.
    internal enum Slots
    {
        None,
        Pistol,
        Long,
    }

    // One gun of the catalog. Stats are firepower, style, reliability, recoil control, ergonomics and accuracy, in
    // the order of GunHelper.InitGun.
    internal sealed class GunDef
    {
        internal readonly string Id;
        internal readonly string Code;
        internal readonly string Tier;
        internal readonly string ClassName;
        internal readonly string NameZh;
        internal readonly string NameEn;
        internal readonly string Maker;
        internal readonly int Value;
        internal readonly int Contraband;
        internal readonly string Line;
        internal readonly int Caliber;
        internal readonly int Repairability;
        internal readonly Slots Slots;
        internal readonly bool Heavy;
        internal readonly bool Antique;
        internal readonly bool Suppressed;
        internal readonly int[] Stats;
        internal readonly string Size;
        // One of the 2077 Add-On's guns (src/AddOn2077.cs): its picture is in that mod.
        internal readonly bool AddOn;
        // The add-on's guns bring their descriptions in guns.tsv; the catalog's are in Catalog.GunTexts (Text.GunDescription).
        internal string DescZh;
        internal string DescEn;
        internal string DescRu;

        internal static GunDef FromHost(G009Data.HostDef h)
        {
            string nameZh = G009Texts.ChineseWeaponName(h.ItemId, h.NameZh);
            string nameEn = G009Texts.EnglishWeaponName(h.ItemId, h.NameEn);
            string className = h.ClassCode == "CLASS_01" ? "中间威力步枪" : h.WeaponClass;
            Slots slots = !h.Moddable || h.IsAddOn2077 ? Slots.None :
                className == "手枪" || h.ClassCode == "CLASS_05" ? Slots.Pistol : Slots.Long;
            return new GunDef(h.ItemId, h.Code, h.TierLabel, className, nameZh, nameEn, h.Maker,
                h.Value, h.ContrabandTier, h.ProductLine, h.Caliber, h.Repairability, slots, h.Heavy, h.Antique,
                h.IntegralSuppressed, (int[])h.BareStats.Clone(), h.GridCols + "x" + h.GridRows, h.IsAddOn2077);
        }

        internal GunDef(string id, string code, string tier, string className, string nameZh, string nameEn, string maker,
            int value, int contraband, string line, int caliber, int repairability, Slots slots, bool heavy, bool antique,
            bool suppressed, int[] stats, string size, bool addOn = false)
        {
            AddOn = addOn;
            Id = id;
            Code = code;
            Tier = tier;
            ClassName = className;
            NameZh = nameZh;
            NameEn = nameEn;
            Maker = maker;
            Value = value;
            Contraband = contraband;
            Line = line;
            Caliber = caliber;
            Repairability = repairability;
            Slots = slots;
            Heavy = heavy;
            Antique = antique;
            Suppressed = suppressed;
            Stats = stats;
            Size = size;
        }
    }

    // One gun mod of the catalog. Slot is rail, barrel, barrel_suppressor, under, stock, magazine or special; a
    // non-zero caliber limits the mod to the catalog's guns of that caliber.
    internal sealed class ModDef
    {
        internal readonly string Id;
        internal readonly string Code;
        internal readonly string Category;
        internal readonly string NameZh;
        internal readonly string NameEn;
        internal readonly string Slot;
        internal readonly int Value;
        internal readonly int Caliber;
        internal readonly int[] Stats;
        internal readonly string Size;

        internal readonly int[] FlatStats;
        internal readonly int Contraband;
        internal readonly int SuppressorLevel;

        internal ModDef(G009Data.AccessoryDef a)
            : this(a.ItemId, a.Code, a.CategoryZh,
                G009Texts.ChineseAccessoryName(a.ItemId, a.NameZh),
                G009Texts.EnglishAccessoryName(a.ItemId, a.NameEn), a.VanillaSlot, a.Value,
                a.Caliber, (int[])a.PctStats.Clone(), a.GridCols + "x" + a.GridRows)
        {
            FlatStats = (int[])a.FlatStats.Clone();
            Contraband = a.ContrabandTier;
            SuppressorLevel = a.SuppressorLevel;
        }

        internal ModDef(string id, string code, string category, string nameZh, string nameEn, string slot, int value,
            int caliber, int[] stats, string size)
        {
            Id = id;
            Code = code;
            Category = category;
            NameZh = nameZh;
            NameEn = nameEn;
            Slot = slot;
            Value = value;
            Caliber = caliber;
            Stats = stats;
            Size = size;
        }
    }
}
