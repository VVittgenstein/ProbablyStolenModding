using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GunsmithExpansion
{
    // The in-game manuals (0.7 list item 38; current/T-007; design in experiments/2026-11-06-manual/design.md). Two items, the Gunsmithing Manual
    // and the Firearms Catalog, open books that the game reads from Books\*.json of the enabled mods at start-up (PaperBookRegistry.LoadMod), one
    // book per language (design section 2.2): gse_manual_zh, _en, _ru, _fr and _ja, gse_catalog_zh, _en, _ru, _fr and _ja (French and Japanese
    // from T-013), written by tools/build_manual.py. Activated, an item opens the book of the game's language (Text.BookLanguage: Chinese, Russian,
    // French, Japanese, English for every other language); a book not loaded falls back to the English one, then to the Chinese one.
    // The items are built as the game's three spiral notebook guides (the plasma cartridge, Ribwich and cybernetic hand appraisal guides,
    // MiscItemDirectory.FuelGuide, RibwichGuide and HandGuide, read 2026-11-07 in game 1.0.0.12), whose picture the manuals' own pictures of the
    // twentieth batch recolour (tools/build_redraw_batch20.py): the document type and tag, "important" as all eight of the game's manuals, the guide
    // paper tag, the paper sheet sounds (BookHelper.InitPaperGuide), value 50, used only by a player who can read (HealthData.CanRead, false with the
    // illiterate start, as for the game's manuals). The value is that of these three guides and of the Chemistry Manual (IL_0078 in FuelGuide,
    // RibwichGuide, HandGuide and ChemistryGuide); the other four manuals are worth 25 (WaterGuide, HydroponicGuide, IngotGuide, WineGuide).
    // Until Textures\Items\gse_manual.png and gse_catalog.png are there the items show two of those guides' pictures, items_misc/manual5 and
    // items_misc/manual4, which differ in colour.
    // Where they come from (VVittgenstein 2026-11-07 20:20, current/T-007 quote 15, final-strategy 281):
    // The gunsmith start puts both in the store's inventory, where the game's starts put their
    // manuals (NewGameData.HandleInitialItem: EmporiumTryAdd(invElement, ...) for the water, hydroponic, metallurgy and chemistry manuals); buying
    // the retired gunsmith service puts both on the counter top, where this mod gives the gunsmith sign and the repair certificate
    // (RetiredGunsmithService) and the game's Retired Chemist service puts its manual (NetworkUpgradeList, backInvinvElement); on a visit of the
    // retired gunsmith each of the two that the store owns nowhere goes on his counter for sale, as Dr. Jackson sells the guides the store lacks
    // (StoreClientList.AddIfNotOwn over EmporiumEntry.GetAllOwnedItems). A save gets none on loading.
    // All of it is hooked by the Harmony patches at the end of this file, so that no other file of the mod changes while T-005 and T-006 change them.
    internal static class Manual
    {
        internal sealed class Book
        {
            // The item's identifier, the name of its picture in Textures\Items, and the start of its books' identifiers.
            internal readonly string ItemId;
            internal readonly string NameZh;
            internal readonly string NameEn;
            internal readonly string DescriptionZh;
            internal readonly string DescriptionEn;
            // The picture in the game's atlas Items/items_misc while the item's own picture is missing.
            internal readonly string GameSprite;
            internal bool Registered;

            internal Book(string itemId, string nameZh, string nameEn, string descriptionZh, string descriptionEn, string gameSprite)
            {
                ItemId = itemId;
                NameZh = nameZh;
                NameEn = nameEn;
                DescriptionZh = descriptionZh;
                DescriptionEn = descriptionEn;
                GameSprite = gameSprite;
            }

            internal string BookId(string language)
            {
                return ItemId + "_" + language;
            }
        }

        // The names are those of the design (section 3); the Russian texts come from src/TextRu.cs by the English ones (Text.Pick).
        internal static readonly Book GunsmithingManual = new Book("gse_manual", "枪匠手册", "Gunsmithing Manual",
            "一本实用手册，收录了修枪、维修证书、测绘与打印、订单等枪匠工作的规则、流程与价格。",
            "A handy manual on the gunsmith's trade: the rules, procedures and prices of gun repair, repair certificates, surveying and printing, orders and more.",
            "manual5");
        internal static readonly Book FirearmsCatalog = new Book("gse_catalog", "枪械目录", "Firearms Catalog",
            "一本实用目录，列出全部枪械型号与可修复度、配件、口径与弹药，并说明枪械名词的含义。",
            "A handy catalog that lists every gun model with its repairability, the gun mods, the calibers and ammunition, and explains what the gun terms mean.",
            "manual4");
        internal static readonly Book[] Books = { GunsmithingManual, FirearmsCatalog };

        internal const int Value = 50;
        // The action of the contents' entries and of the contents button on every page: gse_goto_<page>, pages counted from 1 (tools/build_manual.py).
        internal const string JumpPrefix = "gse_goto_";

        internal static void Register(ModItemDirectory directory)
        {
            if (directory == null)
                return;
            foreach (Book book in Books)
            {
                Book b = book;
                try
                {
                    bool picture = ModHelper.ModFileExists(GunsmithMod.ModId, "Textures/Items/" + b.ItemId + ".png");
                    directory.Add(b.ItemId, () => Create(directory, b, picture));
                    b.Registered = true;
                    GunsmithMod.Log("registered " + b.ItemId + (picture ? "" : ", with the game's picture items_misc/" + b.GameSprite + " until Textures/Items/" + b.ItemId + ".png is there"));
                }
                catch (Exception e)
                {
                    GunsmithMod.Warn("registering " + b.ItemId + " failed: " + e.Message);
                }
            }
        }

        private static GameItem Create(ModItemDirectory directory, Book book, bool picture)
        {
            GameItem item = picture ? directory.Empty().SetSpriteAndShapeFromMod(GunsmithMod.ModId, book.ItemId)
                : directory.Empty().SetSpriteAndShape("Items/items_misc", book.GameSprite);
            item.name = Text.Pick(book.NameZh, book.NameEn);
            item.shortDescription = Text.Pick(book.DescriptionZh, book.DescriptionEn);
            item.EnableTag("DOCUMENT", false);
            item.SetGameItemType("DOCUMENT");
            item.EnableTag("IMPORTANT_TAG", false);
            item.EnableTag("GUIDE_PAPER_TAG", false);
            BookHelper.InitPaperGuide(item);
            item.unitValue = Value;
            item.canActivateSlotItemFunc = (it, inventory, marker) => HealthData.CanRead();
            item.mayActivateSlotItemFunc = (it, inventory, marker) => HealthData.CanRead();
            item.onActivateSlotItemFunc = (it, inventory, marker) => Open(book);
            return item;
        }

        // The game's four difficulties by the rules the manual's numbers depend on (Difficulty.Vanilla, game 1.0.0.12; the same table as
        // DIFFICULTIES in tools/manualtables/book_manual.py, which checks these arrays against it and it against the IL). The Gunsmithing Manual
        // is made once for each, with only its numbers and no difficulty named (gse_manual_<language>_<difficulty>), and once with all four
        // (gse_manual_<language>) (VVittgenstein 2026-11-08 02:26, current/T-007
        // quote 22 point 5; 02:48, quote 23; final-strategy 296). A save whose rules match none of the four, as one of a difficulty another
        // mod registers (Difficulty.Register) or changes (ModHelper.ModifyDifficulty), gets the book with all four.
        private static readonly string[] Difficulties = { "cozy", "normal", "hard", "challenge" };
        private static readonly int[] RetiredSupplierMarkup = { 0, 15, 30, 45 };
        private static readonly int[] MerchantDiscount = { 10, 15, 20, 25 };
        private static readonly float[] AppraisalProgressGain = { 1.25f, 1f, 1f, 0.75f };
        private static readonly int[] AppraisalJoinCost = { 1, 1, 2, 3 };
        private static readonly int[] RetailMarkup = { 20, 15, 0, 0 };

        // The difficulty of the save among the four above, or null.
        internal static string DifficultyOfSave()
        {
            DifficultyRules rules = Difficulty.Rules;
            if (rules == null)
                return null;
            for (int i = 0; i < Difficulties.Length; i++)
            {
                if (rules.retiredSupplierMarkup == RetiredSupplierMarkup[i] && rules.merchantDiscount == MerchantDiscount[i]
                    && rules.appraisalProgressGainMultiplier == AppraisalProgressGain[i] && rules.appraisalJoinCostMultiplier == AppraisalJoinCost[i]
                    && rules.retailMarkup == RetailMarkup[i])
                    return Difficulties[i];
            }
            return null;
        }

        // The book of the game's language, else the English one, else the Chinese one, among the books the game has loaded; in each language
        // first the one made for the save's difficulty, which only the Gunsmithing Manual has.
        internal static string LoadedBookId(Book book)
        {
            List<string> loaded = ModHelper.GetPaperBookIds(GunsmithMod.ModId);
            if (loaded == null)
                return null;
            string language = Text.BookLanguage();
            string difficulty = DifficultyOfSave();
            foreach (string code in new[] { language, "en", "zh" })
            {
                string id = book.BookId(code);
                if (difficulty != null && loaded.Contains(id + "_" + difficulty))
                    return id + "_" + difficulty;
                if (loaded.Contains(id))
                    return id;
            }
            return null;
        }

        private sealed class OpenObservation
        {
            internal readonly string BookId;
            internal PaperUI Shown;

            internal OpenObservation(string bookId)
            {
                BookId = bookId;
            }
        }

        [ThreadStatic]
        private static OpenObservation activeOpen;

        internal static void Open(Book book)
        {
            try
            {
                string id = LoadedBookId(book);
                if (id == null)
                {
                    GunsmithMod.Warn("no book of " + book.ItemId + " is loaded (Books/" + book.BookId("zh") + ".json and the others)");
                    return;
                }
                var observation = new OpenObservation(id);
                OpenObservation previous = activeOpen;
                PaperUI ui;
                activeOpen = observation;
                try
                {
                    ui = ModHelper.OpenPaper(GunsmithMod.ModId, id);
                }
                finally
                {
                    activeOpen = previous;
                }

                if (ui == null)
                    GunsmithMod.Warn(id + " could not be opened");
                else if (!ReferenceEquals(observation.Shown, ui))
                    OnOpened(ui);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("opening " + book.ItemId + ": " + e.Message);
            }
        }

        internal static void OnShown(PaperUI ui)
        {
            OpenObservation observation = activeOpen;
            if (observation != null && ui?.ModId == GunsmithMod.ModId && ui.Data?.id == observation.BookId)
                observation.Shown = ui;
            OnOpened(ui);
        }

        internal static void OnOpened(PaperUI ui)
        {
            string id = ui?.Data?.id;
            if (ui?.ModId != GunsmithMod.ModId || ui.Root == null || id == null ||
                (!id.StartsWith("gse_manual_", StringComparison.Ordinal) && !id.StartsWith("gse_catalog_", StringComparison.Ordinal)))
                return;
            try
            {
                AddJumps(ui);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("contents buttons of " + ui.Id + ": " + e.Message);
            }
            try
            {
                ManualLook.Apply(ui);
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("the game's manual window pictures for " + ui.Id + ": " + e.Message);
            }
        }

        // PaperUI.FlipTo takes the page's index from 0: it shows pageObjects[index] and writes CurrentPage + 1 in the page number
        // PaperUI.ResetBindings clears these actions. Set them again after a rebuild.
        private static void AddJumps(PaperUI ui)
        {
            int pages = ui.PageCount;
            for (int page = 1; page <= pages; page++)
            {
                int index = page - 1;
                ui.OnAction(JumpPrefix + page, () => ui.FlipTo(index));
            }
        }

        // Both books into a place of the store. An item with no room there goes to an owned hopper lying in it, the after-hours inventory while the player
        // is out, the counter top, the inventory, the display case or the front counter, the first with room, and is destroyed when none has
        // (GraphUtils.EmporiumTryAdd).
        internal static void Give(GraphNodeStorage place, string why)
        {
            foreach (Book book in Books)
            {
                if (!book.Registered)
                    continue;
                GraphUtils.EmporiumTryAdd(place, DirectoryMaster.Item(book.ItemId, true));
                GunsmithMod.Log(book.ItemId + " given (" + why + ")");
            }
        }

        // The retired gunsmith's visit: each book the store owns nowhere (the inventory, the counters, the display case, the after-hours inventory and the
        // other places of EmporiumEntry.GetAllOwnedItems, as Dr. Jackson checks) goes on the front counter for sale. The game destroys what the front
        // counter cannot take (PlayerStore.TryAddDirectSellingItemToTable: TryAcceptAllOrDestroy; so before game 1.0.0.12 too, current/T-006), so the books
        // go before all his other goods (RetiredGunsmithManualPostfix), and without room there on the counter top (Sellers.Offer; VVittgenstein 2026-11-07 22:35 and
        // 23:57, current/T-006 quotes 24 and 25). Runs inside the end action of his greeting, which puts out his stock after it: an exception here would
        // stop the stock.
        internal static void OfferMissing()
        {
            try
            {
                if (PlayerStore.Instance == null || EmporiumEntry.Instance == null)
                    return;
                var owned = new HashSet<string>();
                foreach (GameItem item in EmporiumEntry.Instance.GetAllOwnedItems(false, true))
                {
                    if (item != null && item.identifier != null)
                        owned.Add(item.identifier);
                }
                foreach (Book book in Books)
                {
                    if (!book.Registered || owned.Contains(book.ItemId))
                        continue;
                    bool placed = Sellers.Offer(book.ItemId);
                    GunsmithMod.Log("retired gunsmith: " + book.ItemId + (placed ? " on the counter for sale" : " not offered, neither counter has room"));
                }
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("manuals offered by the retired gunsmith: " + e.Message);
            }
        }
    }

    // The original notebook is a scene asset. The book can open while its window or sprite is unavailable.
    internal static class ManualLook
    {
        private const string Notebook = "notebook_manual";
        private const string FallbackLabelName = "GseManualButtonLabel";
        private static readonly Color Paper = new Color32(234, 226, 202, 255);
        private static readonly Color Ink = new Color32(55, 53, 65, 255);
        private static readonly Color ButtonFill = new Color32(100, 74, 49, 255);
        private const int SampleSize = 3;
        private static readonly ConditionalWeakTable<Sprite, Color[]> NotebookSamples = new ConditionalWeakTable<Sprite, Color[]>();

        internal static void Apply(PaperUI ui)
        {
            if (ui.Root == null || ui.Data?.chrome == null)
                return;

            MultiPageUIManager game = MultiPageUIManager.Instance;
            GameObject panel = game != null ? game.panel : null;
            Image background = ui.Root.GetComponent<Image>();
            Image picture = FindNotebook(panel, ui.Root);
            if (background != null)
            {
                background.overrideSprite = null;
                background.sprite = picture != null ? picture.sprite : null;
                background.type = picture != null ? picture.type : Image.Type.Simple;
                background.material = null;
                background.color = picture != null ? Color.white : Paper;
                background.canvasRenderer?.SetColor(Color.white);
            }
            if (picture == null)
            {
                panel = null;
                game = null;
            }

            PaperElementData pageNumber = ui.Data.chrome.Find(e => e?.action == "page_indicator");
            PaperUI.Binding indicator = pageNumber != null ? ui.GetBinding(pageNumber) : null;
            TMP_FontAsset font = indicator?.text != null ? indicator.text.font : null;
            if (indicator?.text != null)
                indicator.text.color = Ink;

            foreach (PaperElementData element in ui.Data.chrome)
            {
                if (element == null)
                    continue;
                PaperUI.Binding binding = ui.GetBinding(element);
                if (binding?.button == null || binding.image == null)
                    continue;
                string nativeSprite = picture != null ? element.sprite : null;
                switch (element.action)
                {
                    case "close":
                        ApplyButton(Child(panel, "CloseButton"), binding, nativeSprite, "×", font);
                        break;
                    case "zoom":
                        ApplyButton(Child(panel, "WindowButton"), binding, nativeSprite, "+", font);
                        break;
                    case "flip_left":
                        ApplyButton(game != null ? game.buttonLeft : null, binding, nativeSprite, "<", font);
                        break;
                    case "flip_right":
                        ApplyButton(game != null ? game.buttonRight : null, binding, nativeSprite, ">", font);
                        break;
                }
            }
        }

        private static Image FindNotebook(GameObject panel, GameObject root)
        {
            Image picture = panel != null ? panel.GetComponent<Image>() : null;
            if (IsLightNotebook(picture))
                return picture;

            foreach (Image other in Resources.FindObjectsOfTypeAll<Image>())
            {
                if (other != picture && other.gameObject.scene.isLoaded &&
                    !other.gameObject.name.StartsWith("paper_", StringComparison.Ordinal) &&
                    !other.transform.IsChildOf(root.transform) && IsLightNotebook(other))
                    return other;
            }
            return null;
        }

        private static bool IsLightNotebook(Image image)
        {
            if (image == null || image.sprite == null || image.sprite.name != Notebook || image.overrideSprite != image.sprite || image.color.a < 0.99f)
                return false;

            Color[] samples = NotebookSamples.GetValue(image.sprite, SampleNotebook);
            float inkLuminance = Luminance(Ink);
            foreach (Color paper in samples)
            {
                if (paper.a < 0.99f || (Luminance(paper * image.color) + 0.05f) / (inkLuminance + 0.05f) < 4.5f)
                    return false;
            }
            return samples.Length > 0;
        }

        // The center samples describe the writing area. Cache the sprite colors so the current UI tint can be checked on each opening.
        private static Color[] SampleNotebook(Sprite sprite)
        {
            try
            {
                Texture2D texture = sprite.texture;
                Rect rect = sprite.textureRect;
                if (texture == null || rect.width <= 0f || rect.height <= 0f)
                    return Array.Empty<Color>();

                Vector2 size = rect.size * 0.2f;
                var area = new Rect(rect.center - size * 0.5f, size);
                if (!texture.isReadable)
                    return ReadNotebookOnGpu(texture, area);

                var colors = new Color[SampleSize * SampleSize];
                for (int y = 0; y < SampleSize; y++)
                {
                    int py = Mathf.FloorToInt(area.y + (y + 0.5f) * area.height / SampleSize);
                    for (int x = 0; x < SampleSize; x++)
                    {
                        int px = Mathf.FloorToInt(area.x + (x + 0.5f) * area.width / SampleSize);
                        colors[y * SampleSize + x] = texture.GetPixel(px, py);
                    }
                }
                return colors;
            }
            catch (UnityException)
            {
                return Array.Empty<Color>();
            }
        }

        private static Color[] ReadNotebookOnGpu(Texture2D texture, Rect area)
        {
            RenderTexture previous = RenderTexture.active;
            bool previousSrgb = GL.sRGBWrite;
            RenderTexture target = null;
            Texture2D pixels = null;
            try
            {
                target = RenderTexture.GetTemporary(SampleSize, SampleSize, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                pixels = new Texture2D(SampleSize, SampleSize, TextureFormat.RGBA32, false);
                GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear && target.sRGB;
                Graphics.Blit(texture, target,
                    new Vector2(area.width / texture.width, area.height / texture.height),
                    new Vector2(area.x / texture.width, area.y / texture.height));
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, SampleSize, SampleSize), 0, 0, false);
                return pixels.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                GL.sRGBWrite = previousSrgb;
                if (target != null)
                    RenderTexture.ReleaseTemporary(target);
                if (pixels != null)
                    UnityEngine.Object.Destroy(pixels);
            }
        }

        private static float Luminance(Color color)
        {
            Color linear = color.linear;
            return 0.2126f * linear.r + 0.7152f * linear.g + 0.0722f * linear.b;
        }

        private static GameObject Child(GameObject parent, string name)
        {
            Transform child = parent != null ? parent.transform.Find(name) : null;
            return child != null ? child.gameObject : null;
        }

        private static void ApplyButton(GameObject source, PaperUI.Binding binding, string spriteName, string glyph, TMP_FontAsset font)
        {
            Image picture = source != null ? source.GetComponent<Image>() : null;
            Sprite sprite = picture != null ? picture.sprite : null;
            if (sprite == null && !string.IsNullOrEmpty(spriteName))
            {
                foreach (Image other in Resources.FindObjectsOfTypeAll<Image>())
                {
                    if (other.gameObject.scene.isLoaded && other.sprite != null && other.sprite.name == spriteName &&
                        other.GetComponentInParent<MultiPageUIManager>(true) != null)
                    {
                        picture = other;
                        sprite = other.sprite;
                        break;
                    }
                }
            }

            Transform existing = binding.image.transform.Find(FallbackLabelName);
            binding.image.overrideSprite = null;
            binding.image.material = null;
            binding.image.sprite = sprite;
            binding.image.type = sprite != null ? picture.type : Image.Type.Simple;
            binding.image.color = sprite != null ? Color.white : ButtonFill;
            Button original = sprite != null ? picture.GetComponent<Button>() : null;
            if (original != null)
            {
                binding.button.colors = original.colors;
                binding.button.spriteState = original.spriteState;
                binding.button.transition = original.transition;
            }
            else
            {
                binding.button.colors = ColorBlock.defaultColorBlock;
                binding.button.spriteState = default(SpriteState);
                binding.button.transition = Selectable.Transition.ColorTint;
            }

            if (sprite != null)
            {
                if (existing != null)
                    existing.gameObject.SetActive(false);
                return;
            }

            TextMeshProUGUI label;
            if (existing == null)
            {
                var host = new GameObject(FallbackLabelName, typeof(RectTransform));
                var rect = (RectTransform)host.transform;
                rect.SetParent(binding.image.transform, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                label = host.AddComponent<TextMeshProUGUI>();
                label.alignment = TextAlignmentOptions.Center;
                label.raycastTarget = false;
                label.richText = false;
                label.enableWordWrapping = false;
                label.enableAutoSizing = true;
                label.fontSizeMin = 6f;
                label.fontSizeMax = 40f;
                label.color = Paper;
            }
            else
            {
                label = existing.GetComponent<TextMeshProUGUI>();
                label.gameObject.SetActive(true);
            }
            if (font != null)
                label.font = font;
            label.text = glyph;
        }
    }

    [HarmonyPatch(typeof(PaperUI), nameof(PaperUI.Show))]
    internal static class ManualShowPatch
    {
        private static void Postfix(PaperUI __instance)
        {
            Manual.OnShown(__instance);
        }
    }

    [HarmonyPatch(typeof(PaperUI), "Rebuild")]
    internal static class ManualRebuildPatch
    {
        private static void Postfix(PaperUI __instance)
        {
            Manual.OnOpened(__instance);
        }
    }

    [HarmonyPatch(typeof(PaperUI), "HandleAction")]
    internal static class ManualZoomPatch
    {
        private static void Postfix(PaperUI __instance, string action)
        {
            if (action == "zoom")
                Manual.OnOpened(__instance);
        }
    }


    // Invoked by the game's new-game hook after the starting items are in place.
    internal static class ManualStartHook
    {
        internal static void OnNewGameStarted(string startId)
        {
            try
            {
                if (NewGameData.Instance != null && NewGameData.Instance.startType == NewGameData.StartType.GUNSMITH && EmporiumEntry.Instance != null)
                    Manual.Give(EmporiumEntry.Instance.invElement, "gunsmith start");
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("manuals with the gunsmith start: " + e.Message);
            }
        }
    }

    // Buying the retired gunsmith service. NetworkUpgrade.Unlock runs the service's own action (his starter kit on the counter top) and then raises
    // ModHook.OnNetworkUpgradeUnlocked, where RetiredGunsmithService gives the sign, the certificate and the pistol cabinet; this subscriber runs after it. The
    // gunsmith start sets the service unlocked without Unlock (NewGameData.HandleInitialItem), so the start does not get the books twice. In game 1.0.0.12
    // Unlock is called by the network window (WildUIManager.OnUnlockClicked, WildNetworkUI.OnUseClicked), by starting perks only for the two water taps,
    // and by kits of the developer panel.
    internal static class ManualServiceHook
    {
        internal static void OnUpgradeUnlocked(string id)
        {
            try
            {
                if (id == NetworkUpgrade.RETIRED_GUNSMITH && EmporiumEntry.Instance != null)
                    Manual.Give(EmporiumEntry.Instance.backInvinvElement, "retired gunsmith service");
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("manuals with the retired gunsmith service: " + e.Message);
            }
        }
    }

    // The retired gunsmith's visit. His stock goes out in the end action of his greeting; Sellers.BeforeStock puts an action at the front of it, so the
    // one added last goes out first. With a priority below the default this postfix runs after RetiredGunsmithPatch (Harmony runs a method's
    // postfixes from the highest priority down), whose goods (a gun cabinet, the repair goods) are put before the game's:
    // the books go out before all of them.
    [HarmonyPatch(typeof(StoreClientListSpec), nameof(StoreClientListSpec.CreateRetiredGunsmith))]
    [HarmonyPriority(Priority.Low)]
    internal static class RetiredGunsmithManualPostfix
    {
        private static void Postfix(StoreClient __result)
        {
            try
            {
                if (__result != null && !Sellers.BeforeStock(__result, Manual.OfferMissing))
                    GunsmithMod.Warn("the retired gunsmith has no line that puts out his stock; no manuals offered");
            }
            catch (Exception e)
            {
                GunsmithMod.Warn("manuals with the retired gunsmith: " + e.Message);
            }
        }
    }
}
