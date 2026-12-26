using System;
using System.Collections.Generic;
using System.Globalization;

namespace F5ForceSave
{
    // Texts shown in the game: Chinese when the game language is Chinese, Russian when it is Russian, English otherwise.
    internal static class Text
    {
        private static string LanguageCode()
        {
            UnityEngine.Localization.Locale locale = ModHelper.GetCurrentLocale();
            return locale != null ? locale.Identifier.Code : null;
        }

        internal static string T(string zh, string en, string ru)
        {
            string code = LanguageCode();
            if (code != null && code.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                return zh;
            if (code != null && code.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
                return ru;
            return en;
        }

        private static string Clock(DateTime time)
        {
            return time.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        // 1.8.0: the modifiers of the three keys (KeyModifier.cs). The rows in the Key Binds section of the game options.
        internal static string SaveModifierOptionLabel()
        {
            return T("附加存档键的修饰键（F5 存档 Mod）", "Extra save key modifier (F5 Quick Save)", "Модификатор доп. клавиши сохранения (F5 Quick Save)");
        }

        internal static string LoadModifierOptionLabel()
        {
            return T("快速读档的修饰键（F5 存档 Mod）", "Quick load: modifier (F5 Quick Save mod)", "Быстрая загрузка: модификатор (мод F5 Quick Save)");
        }

        internal static string F5LoadModifierOptionLabel()
        {
            return T("读取 F5 存档的修饰键（F5 存档 Mod）", "Load F5 save: modifier (F5 Quick Save mod)", "Загрузка сохранения F5: модификатор (мод F5 Quick Save)");
        }

        // The choices of those rows, in the order of KeyModifier.
        internal static System.Collections.Generic.IList<string> ModifierChoices()
        {
            return new System.Collections.Generic.List<string> { T("无", "None", "Нет"), "Ctrl", "Shift", "Alt" };
        }

        // The entries in this mod's settings window in the Mods panel.
        internal static string SaveModifierSettingLabel()
        {
            return T("附加存档键的修饰键", "Extra save key modifier", "Модификатор доп. клавиши сохранения");
        }

        internal static string LoadModifierSettingLabel()
        {
            return T("读档键的修饰键", "Load key modifier", "Модификатор клавиши загрузки");
        }

        internal static string F5LoadModifierSettingLabel()
        {
            return T("读 F5 存档键的修饰键", "F5 save load key modifier", "Модификатор клавиши загрузки сохранения F5");
        }

        internal static string ModifierSettingTooltip()
        {
            return T("与这个键一起按住的键，例如选 Ctrl 后用 Ctrl+F5。选 None 时，只在没有按住 Ctrl、Shift、Alt 时生效。也可以在游戏选项的“按键绑定”中修改。",
                "The key to hold together with this key, for example Ctrl for Ctrl+F5. With None the key works only while Ctrl, Shift and Alt are not held. Can also be changed under Key Binds in the game options.",
                "Клавиша, которую нужно удерживать вместе с этой клавишей, например Ctrl для Ctrl+F5. При None клавиша действует, только если не удерживаются Ctrl, Shift и Alt. Можно изменить и в настройках игры, в разделе «Назначение клавиш».");
        }

        internal static string CountSettingLabel() { return T("每局保留份数", "Recent saves per run", "Последних сохранений"); }
        internal static string Unlimited() { return T("不限制", "Unlimited", "Без лимита"); }
        internal static string CountSettingTooltip()
        {
            return T("每个对局合计保留最近 1 至 100 份 F5 存档和游戏存档，包括定时自动存档。将滑块移到最左端可选“不限制”。从主菜单打开读档界面即可核对最近对局的份数。核对前保留全部。",
                "Keep the most recent 1 to 100 saves per run, including F5 saves and all game saves. Move the slider fully left for unlimited saves. Open Load Game from the main menu to count saves for the most recent run. All are kept until counted.",
                "Оставлять от 1 до 100 последних сохранений за игру, включая F5 и автосохранения. Крайнее левое положение снимает лимит. Откройте загрузку из главного меню для подсчёта сохранений последней игры. До подсчёта сохраняются все записи.");
        }

        internal static string CountNotice()
        {
            return T("请在主菜单打开一次读档界面，此后存档时将按上限逐步清理旧存档。",
                "Open Load Game once from the main menu\nto trim older saves to the limit as you save.",
                "Один раз откройте загрузку из главного меню,\nчтобы при сохранении удалялись записи сверх лимита.");
        }

        internal static string SnapshotLabel() { return T("顾客快照", "Customer snapshots", "Снимки клиентов"); }
        internal static string SnapshotTooltip()
        {
            return T("开启后，可在柜台有顾客时保存对话与议价进度。请在对话等待确认、出现选项或议价时存档。关闭后仍会读取已有快照。",
                "Save the customer, dialogue and prices when waiting for a response, choosing a reply or haggling. Existing snapshots still load when this is off.",
                "Сохранять клиента, диалог и цены при ожидании ответа, выборе реплики или торге. Готовые снимки загружаются и при выключенной настройке.");
        }

        internal static string OldPlus()
        {
            return T("检测到旧版 F5 存档加强版。顾客快照已合并到 F5 存档。请更新或停用旧加强版。",
                "An older F5 Quick Save Plus is running. F5 Quick Save now includes customer snapshots. Please update or disable Plus.",
                "Включена старая версия F5 Quick Save Plus. Снимки клиентов теперь доступны в F5 Quick Save. Обновите или отключите Plus.");
        }

        internal static string SnapshotDisabled()
        {
            return T("顾客快照字段表缺失或与游戏版本不符，本次启动已停用顾客快照。普通 F5 存档仍可用。请更新 F5 存档。",
                "The snapshot field list is missing or does not match this game version. Snapshots are disabled for this session. Regular F5 saves still work. Please update F5 Quick Save.",
                "Таблица полей отсутствует или не соответствует версии игры. Снимки клиентов отключены до перезапуска. Обычные сохранения F5 работают. Обновите F5 Quick Save.");
        }

        internal static string BasicSaved()
        {
            return T("\n顾客快照保存失败，已生成普通 F5 存档", "\nSnapshot failed. Saved as a regular F5 save", "\nСнимок не создан. Сделано обычное сохранение F5");
        }

        internal static string MissingHistory()
        {
            return T("找不到这份 F5 存档，游戏已读取本局最新存档。", "The F5 save file is missing. The game loaded the latest save for this run.", "Файл сохранения F5 отсутствует. Загружено последнее сохранение этой игры.");
        }

        private static string ApplyName()
        {
            return LocHelper.GetLocalizedMainMenu("option_apply", new object[0]);
        }

        private static string EndDayName()
        {
            return LocHelper.GetLocalizedOrDefault("UI", "ui_end_day", "End the Day");
        }

        // T-031: the save before sleeping (SaveSettings.SleepKey, SleepSave).
        internal static string ExitSettingLabel()
        {
            return T("退出时自动存档",
                "Save on exit",
                "Сохранять при выходе");
        }

        internal static string ExitSettingTooltip()
        {
            if (F5LoadKey.Current == UnityEngine.KeyCode.None)
                return T("勾选后，在店内返回主菜单或退出游戏时先保存一份 F5 存档。读档界面标“| F5”，计入本局的存档总数。",
                    "When on, returning to the main menu or quitting while in the shop first makes an F5 save: it is marked \"| F5\" on the Load Game screen, and it counts toward the total for this run.",
                    "Если включено, при выходе в главное меню или из игры в магазине сначала делается сохранение F5: на экране загрузки оно помечено «| F5» и учитывается в общем числе сохранений.");
            string key = F5LoadKey.Name();
            return T("勾选后，在店内返回主菜单或退出游戏时先保存一份 F5 存档。读档界面标“| F5”，按 " + key + " 可以读取，计入本局的存档总数。",
                "When on, returning to the main menu or quitting while in the shop first makes an F5 save: it is marked \"| F5\" on the Load Game screen, " + key + " loads it, and it counts toward the total for this run.",
                "Если включено, при выходе в главное меню или из игры в магазине сначала делается сохранение F5: на экране загрузки оно помечено «| F5», " + key + " загружает его, и оно учитывается в общем числе сохранений.");
        }

        internal static string SoldLoadLabel()
        {
            return T("已售物品读档与开门加速",
                "Faster sold-item load and opening",
                "Ускорение загрузки и открытия для проданного");
        }

        internal static string SoldLoadTooltip()
        {
            return T("勾选时，在售出大量物品时加速读档恢复已售物品记录、单次多件出售登记与次日开门结算，不改变任何存档内容或结算结果。取消勾选后按游戏原版方式处理。点击“{Apply}”后生效，不需要重启游戏。",
                "When on, speeds up restoring sold items on load, recording multi-item sales, and next-day shop opening when many items have been sold, without changing save files or game outcomes. When off, uses the game's original handling. Takes effect after \"{Apply}\", without a restart.",
                "Если включено, ускоряет восстановление проданных предметов при загрузке, запись групповых продаж и расчёт при открытии магазина на следующий день при большом числе продаж без изменения файлов сохранений и игровых результатов. Если выключено, используется исходная обработка игры. Действует после «{Apply}», без перезапуска.").Replace("{Apply}", ApplyName());
        }

        internal static string SoldCompactLabel()
        {
            return T("精简已售物品存档",
                "Compact sold-item save data",
                "Сжатие данных о проданных предметах");
        }

        internal static string SoldCompactTooltip()
        {
            return T("勾选时，在已售物品数据较大时精简其中的默认标签字段以减小存档体积，核对标签还原结果后才会替换，不改变物品数据，关闭或卸载本 Mod 后游戏原版仍可直接读取。取消勾选后按游戏原版方式写入。点击“{Apply}”后生效，不需要重启游戏。",
                "When on, omits default tag fields in large sold-item save data to reduce save file size, replacing the text only after verifying an identical round-trip; item data stays unchanged and vanilla saves remain directly readable if disabled or uninstalled. When off, writes the game's original format. Takes effect after \"{Apply}\", without a restart.",
                "Если включено, при большом объёме данных о проданных предметах опускает поля тегов со значениями по умолчанию для уменьшения файла сохранения, выполняя замену только после проверки точного совпадения; данные предметов не меняются, и обычная игра читает сохранение напрямую даже после отключения или удаления мода. Если выключено, используется исходный формат игры. Действует после «{Apply}», без перезапуска.").Replace("{Apply}", ApplyName());
        }

        internal static string EntryOptionsLabel()
        {
            return T("进店跳过未改动设置重复写盘",
                "Skip unchanged settings writes on load",
                "Пропуск повторной записи настроек при входе");
        }

        internal static string EntryOptionsTooltip()
        {
            return T("勾选时，进入店铺且音量、画面与按键设置均与已保存记录一致时，跳过进店时的重复磁盘写入，照常应用画面与音频设置。在游戏选项中点击应用时仍照常保存。取消勾选后按游戏原版方式写盘。点击“{Apply}”后生效，不需要重启游戏。",
                "When on, skips redundant disk writes on entering the shop when audio, display, and key bind settings already match the saved file, while keeping all runtime audio and display effects; applying changes in the game options still writes normally. When off, uses the game's original writes. Takes effect after \"{Apply}\", without a restart.",
                "Если включено, при входе в магазин пропускает повторную запись на диск, если настройки звука, экрана и клавиш уже совпадают с сохранённым файлом, сохраняя все эффекты звука и экрана; применение изменений в настройках игры по-прежнему сохраняется как обычно. Если выключено, используется исходная запись игры. Действует после «{Apply}», без перезапуска.").Replace("{Apply}", ApplyName());
        }

        internal static string EncodeLabel()
        {
            return T("存档时减少界面刷新",
                "Reduce inventory redraws while saving",
                "Сократить перерисовку при сохранении");
        }

        internal static string EncodeTooltip()
        {
            return T("保存库存时，跳过物品界面的临时移动和重复刷新。物品越多，节省的时间越多。取消勾选后按游戏原版方式处理。点击“{Apply}”后生效。",
                "Skips moving and redrawing inventory windows during a save. This saves more time with large inventories. Turn off to use the game's usual method. Takes effect after \"{Apply}\".",
                "При сохранении пропускает временное перемещение и повторную отрисовку окон инвентаря. Чем больше предметов, тем больше экономия времени. Отключите для штатной обработки. Вступает в силу после нажатия «{Apply}».").Replace("{Apply}", ApplyName());
        }

        internal static string CustomerFieldsLabel()
        {
            return T("加速顾客快照读写",
                "Faster customer snapshots",
                "Ускорить запись и чтение снимков клиентов");
        }

        internal static string CustomerFieldsTooltip()
        {
            return T("保存和读取顾客快照时，直接访问游戏顾客与对话的公开字段。保留快照校验和其他 Mod 的联动。此项不改变是否保存顾客快照的设置。点击“{Apply}”后生效。",
                "Reads and writes public customer and dialogue fields directly. Snapshot checks and other mods’ integrations still run. This option does not turn customer snapshots on or off. Takes effect after \"{Apply}\".",
                "При сохранении и загрузке снимков напрямую обращается к открытым полям клиентов и диалогов игры. Проверка снимков и взаимодействие с другими модами сохраняются. Эта настройка не включает и не отключает снимки. Действует после нажатия «{Apply}».").Replace("{Apply}", ApplyName());
        }

        internal static string ShutterMoving()
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("卷帘门正在移动，停稳后再存档。",
                "Wait until the shutter stops moving before saving.",
                "Дождитесь остановки ворот перед сохранением.");
            return T("卷帘门正在移动，停稳后再按 {key}。",
                "Wait until the shutter stops moving, then press {key}.",
                "Дождитесь остановки ворот и нажмите {key}.").Replace("{key}", SaveKey.Name());
        }

        internal static string NoKey() { return T("无", "None", "Нет"); }
        internal static string ClearKeyHint()
        {
            return T("按 Backspace 或 Delete 可清除。",
                "Press Backspace or Delete to clear.",
                "Backspace или Delete очищает клавишу.");
        }

        internal static string SleepSettingLabel()
        {
            return T("睡前自动存档", "Save before sleeping", "Сохранять перед сном");
        }

        internal static string SleepSettingTooltip()
        {
            if (F5LoadKey.Current == UnityEngine.KeyCode.None)
                return T("勾选后，每晚点击“" + EndDayName() + "”时先保存一份 F5 存档。读档界面标“| F5”，计入本局的存档总数。",
                    "When on, clicking \"" + EndDayName() + "\" each night first makes an F5 save: it is marked \"| F5\" on the Load Game screen, and it counts toward the total for this run.",
                    "Если включено, каждый вечер при нажатии «" + EndDayName() + "» сначала делается сохранение F5: на экране загрузки оно помечено «| F5» и учитывается в общем числе сохранений.");
            string key = F5LoadKey.Name();
            return T("勾选后，每晚点击“" + EndDayName() + "”时先保存一份 F5 存档。读档界面标“| F5”，按 " + key + " 可以读取，计入本局的存档总数。",
                "When on, clicking \"" + EndDayName() + "\" each night first makes an F5 save: it is marked \"| F5\" on the Load Game screen, " + key + " loads it, and it counts toward the total for this run.",
                "Если включено, каждый вечер при нажатии «" + EndDayName() + "» сначала делается сохранение F5: на экране загрузки оно помечено «| F5», " + key + " загружает его, и оно учитывается в общем числе сохранений.");
        }

        // T-031: the messages of the save before sleeping, shown when the next morning begins (SleepSave). extra: SavedRegenerated
        // or empty.
        internal static string SleepSaved(int day, PlayerStore.StoreState state, DateTime time, string extra)
        {
            string phase = Phase(state);
            if (F5LoadKey.Current == UnityEngine.KeyCode.None)
                return T("睡前已存档：第" + day + "天" + phase + " " + Clock(time) + extra + "。",
                    "Saved before sleeping: day " + day + ", " + phase + ", " + Clock(time) + extra + ".",
                    "Сохранено перед сном: день " + day + ", " + phase + ", " + Clock(time) + extra + ".");
            string key = F5LoadKey.Name();
            return T("睡前已存档：第" + day + "天" + phase + " " + Clock(time) + extra + "，按 " + key + " 读取。",
                "Saved before sleeping: day " + day + ", " + phase + ", " + Clock(time) + extra + ". " + key + " loads it.",
                "Сохранено перед сном: день " + day + ", " + phase + ", " + Clock(time) + extra + ". " + key + " загружает это сохранение.");
        }

        internal static string SleepNotSaved(string reason)
        {
            return T("睡前没有存档：", "No save before sleeping: ", "Сохранение перед сном не сделано: ") + reason;
        }

        internal static string SleepFailed()
        {
            return T("睡前存档失败，详见 Player.log。", "The save before sleeping failed, see Player.log.", "Сохранение перед сном не удалось, подробности в Player.log.");
        }

        // 1.8.0: the question before the limit is lowered (SaveSettingsUi).
        internal static string LowerLimitTitle() { return T("减少保留份数", "Keep fewer saves", "Уменьшить число сохранений"); }
        internal static string LowerLimitLine1(int n)
        {
            return T("每个对局合计保留最近 " + n + " 份存档。", "Keep the last " + n + " saves per run.", "Новый лимит на игру составляет " + n + ".");
        }
        internal static string LowerLimitLine2()
        {
            return T("应用设置时保留已有存档。", "Applying this setting keeps all current saves.", "При применении настройки все записи сохранятся.");
        }
        internal static string LowerLimitLine3()
        {
            return T("超出上限时，每次存档后总数最多减少一份，优先删除最旧的存档。", "Above the limit, the total falls by at most one per save, oldest first.", "Сверх лимита записей станет меньше на одну. Первыми удаляются старые.");
        }

        internal static string ConfirmButton()
        {
            return T("确认", "Confirm", "Подтвердить");
        }

        internal static string CancelButton()
        {
            return T("取消", "Cancel", "Отмена");
        }

        // 1.8.0: the second line under an F5 save on the Load Game screen (SaveDetails, from pull request #1).
        internal static string DetailState(int state)
        {
            switch (state)
            {
                case (int)PlayerStore.StoreState.MORNING: return T("开店前", "Before opening", "До открытия");
                case (int)PlayerStore.StoreState.OPEN: return T("营业中", "Shop open", "Магазин открыт");
                case (int)PlayerStore.StoreState.CLOSED: return T("打烊后", "After closing", "После закрытия");
                default: return T("店铺状态未知", "Shop state unknown", "Состояние магазина неизвестно");
            }
        }

        internal static string DetailWaiting(int waiting)
        {
            return T("排队 " + waiting + " 人", "Waiting: " + waiting, "В очереди: " + waiting);
        }

        internal static string DetailWentOut(bool wentOut)
        {
            return wentOut ? T("已外出", "Went out tonight", "Уже выходил сегодня") : T("未外出", "Not out tonight", "Ещё не выходил");
        }

        // Added after the day and money of a save on the Load Game screen.
        internal static string SaveKind(bool quick)
        {
            if (quick)
                return " | F5";
            return T(" | 自动", " | Auto", " | Авто");
        }

        private static string Phase(PlayerStore.StoreState state)
        {
            switch (state)
            {
                case PlayerStore.StoreState.OPEN: return T("营业中", "open", "магазин открыт");
                case PlayerStore.StoreState.CLOSED: return T("打烊后", "after closing", "после закрытия");
                default: return T("早上", "morning", "утро");
            }
        }

        private static string ReturnPoint(SavePreviewData last)
        {
            if (last == null)
                return "";
            string clock = Clock(last.lastSaveDateTime);
            return T("现在退出会回到第" + last.dayCount + "天 " + clock + " 的存档。",
                " Quitting now returns to the save of day " + last.dayCount + " at " + clock + ".",
                " Если выйти сейчас, игра вернётся к сохранению дня " + last.dayCount + " (" + clock + ").");
        }

        internal static string Saved(int day, PlayerStore.StoreState state, DateTime time, bool withCounter, int waiting)
        {
            string phase = Phase(state);
            return T("已存档：第" + day + "天" + phase + " " + Clock(time)
                    + (withCounter ? "，已记录柜台顾客" : "")
                    + (waiting > 0 ? "，排队顾客 " + waiting + " 位" : ""),
                "Saved: day " + day + ", " + phase + ", " + Clock(time)
                    + (withCounter ? ", with the customer at the counter" : "")
                    + (waiting > 0 ? ", " + waiting + " customer(s) waiting" : ""),
                "Сохранено: день " + day + ", " + phase + ", " + Clock(time)
                    + (withCounter ? ", вместе с клиентом у прилавка" : "")
                    + (waiting > 0 ? ", клиентов в очереди: " + waiting : ""));
        }

        internal static string Busy()
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("顾客正在移动或对话尚未停顿。请在对话等待确认、出现选项或结束后再存档。",
                    "The customer is still walking or talking. Save when a line has finished, choices are shown, or the conversation is over.",
                    "Клиент ещё идёт или говорит. Сохранитесь, когда реплика закончится, появятся варианты ответа или разговор завершится.");
            string key = SaveKey.Name();
            return T("顾客正在移动或对话尚未停顿。请在对话等待确认、出现选项或结束后再按 " + key + "。",
                "The customer is still walking or talking. Press " + key + " when a line has finished, choices are shown, or the conversation is over.",
                "Клиент ещё идёт или говорит. Нажмите " + key + ", когда реплика закончится, появятся варианты ответа или разговор завершится.");
        }

        internal static string Security()
        {
            return T("逮捕、枪战或保安在场时不能存档。", "Can't save during an arrest or a shootout, or while security is here.",
                "Нельзя сохраниться во время ареста или перестрелки, а также пока здесь охрана.");
        }

        internal static string Inspecting()
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("检查物品时不能存档，关闭检查界面后再存档。",
                    "Can't save while inspecting an item. Close the inspection before saving.",
                    "Нельзя сохраниться во время осмотра предмета. Закройте осмотр перед сохранением.");
            string key = SaveKey.Name();
            return T("检查物品时不能存档，关闭检查界面后再按 " + key + "。", "Can't save while inspecting an item. Close the inspection, then press " + key + ".",
                "Нельзя сохраниться во время осмотра предмета. Закройте осмотр и нажмите " + key + ".");
        }

        internal static string Phone()
        {
            return T("通话中不能存档。", "Can't save during a phone call.", "Нельзя сохраниться во время телефонного разговора.");
        }

        internal static string CounterNotStorable(SavePreviewData last)
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("无法保存柜台顾客的数据，详见 Player.log。请在顾客离开后再存档。",
                    "The customer at the counter can't be stored right now (see Player.log). Save after they leave.",
                    "Клиента у прилавка сейчас нельзя сохранить (подробности в Player.log). Сохранитесь после того, как он уйдёт.") + ReturnPoint(last);
            string key = SaveKey.Name();
            return T("无法保存柜台顾客的数据，详见 Player.log。请在顾客离开后再按 " + key + "。",
                "The customer at the counter can't be stored right now (see Player.log). Press " + key + " after they leave.",
                "Клиента у прилавка сейчас нельзя сохранить (подробности в Player.log). Нажмите " + key + ", когда он уйдёт.") + ReturnPoint(last);
        }

        internal static string QueueNotStorable(SavePreviewData last)
        {
            return T("无法保存排队顾客的数据，详见 Player.log。",
                "The waiting customers can't be stored right now (see Player.log).",
                "Клиентов в очереди сейчас нельзя сохранить (подробности в Player.log).") + ReturnPoint(last);
        }

        // 0.8.0 (T-029, plan section 10, text 1): added after Saved when waiting customers were left out of the snapshot;
        // they are created again by identifier after loading, and one that cannot be created does not come back.
        internal static string SavedRegenerated(int count)
        {
            return T("\n有 " + count + " 位排队顾客的数据无法完整保存。读档时会重新生成，无法生成的不再出现",
                "\nIncomplete snapshots for " + count + " waiting customer(s). They are recreated on load. Any that can't be recreated won't come back",
                "\nНеполные снимки клиентов в очереди (" + count + "). При загрузке игра создаст их заново. Те, кого создать не удастся, не вернутся");
        }

        // 0.8.0 (plan section 10, text 2): a customer on the chemical feedback list (they come back after a chemical was
        // sold and join the line when the shop next opens) carries something an F5 save can't store.
        internal static string FeedbackNotStorable(SavePreviewData last)
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("无法保存一位购买化学品后将再次来访的顾客，详见 Player.log。请在次日开门后再存档。",
                    "A customer who will come back after today's chemical sales can't be stored right now (see Player.log). Save after the shop opens tomorrow.",
                    "Покупателя, который вернётся после сегодняшней продажи химикатов, сейчас нельзя сохранить (подробности в Player.log). Сохранитесь завтра после открытия.") + ReturnPoint(last);
            string key = SaveKey.Name();
            return T("无法保存一位购买化学品后将再次来访的顾客，详见 Player.log。请在次日开门后再按 " + key + "。",
                "A customer who will come back after today's chemical sales can't be stored right now (see Player.log). Press " + key + " after the shop opens tomorrow.",
                "Клиента, который вернётся после сегодняшней продажи химикатов, сейчас нельзя сохранить (подробности в Player.log). Нажмите " + key + " завтра после открытия магазина.") + ReturnPoint(last);
        }

        // 0.8.0 (plan section 10, text 3): the window that names mods whose objects on customers an F5 save can't store
        // (IncompatibleNotice). names: the mods' names from their manifests; url: this mod's Workshop page.
        internal static string IncompatibleTitle()
        {
            return T("有 Mod 与顾客快照不兼容", "Some mods are incompatible with customer snapshots", "Некоторые моды несовместимы со снимками клиентов");
        }

        internal static string IncompatibleBody(System.Collections.Generic.List<string> names, string url, bool saved)
        {
            string zh = string.Join("、", names.ToArray());
            string other = string.Join(", ", names.ToArray());
            if (!saved)
                return T("无法保存 " + zh + " 添加的顾客数据，这次没有存档。请在受影响的顾客离开后再存档。\n\n兼容说明见 F5 存档的创意工坊页面。\n" + url,
                    "Customer data from " + other + " cannot be saved, so no save was made. Save again after the affected customers have left.\n\nSee the compatibility notes on the F5 Quick Save Workshop page.\n" + url,
                    "Не удалось сохранить данные клиентов из модов " + other + ", поэтому сохранение не создано. Сохранитесь снова, когда эти клиенты уйдут.\n\nСведения о совместимости на странице F5 Quick Save в Мастерской.\n" + url);
            return T("无法保存 " + zh + " 添加的顾客数据。读档时会重新生成受影响的排队顾客，无法生成的不再出现。此类顾客在柜台时无法存档。\n\n兼容说明见 F5 存档的创意工坊页面。\n" + url,
                "Customer data from " + other + " cannot be saved. Affected waiting customers are recreated on load, and any that can't be recreated won't come back. You cannot save while one is at the counter.\n\nSee the compatibility notes on the F5 Quick Save Workshop page.\n" + url,
                "Не удалось сохранить данные клиентов из модов " + other + ". При загрузке игра создаст таких клиентов в очереди заново. Те, кого создать не удастся, не вернутся. Пока такой клиент у прилавка, сохранить игру нельзя.\n\nСведения о совместимости на странице F5 Quick Save в Мастерской.\n" + url);
        }

        internal static string CopyLinkButton()
        {
            return T("复制链接", "Copy link", "Скопировать ссылку");
        }

        internal static string GotItButton()
        {
            return T("确定", "OK", "Понятно");
        }

        internal static string TemporaryNotEmpty()
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("临时区域的物品无法保存。请将物品移回店内再存档。",
                    "Items in a temporary area are not saved. Move them back before saving.",
                    "Предметы во временной области не сохраняются. Верните их в магазин перед сохранением.");
            string key = SaveKey.Name();
            return T("临时区域的物品无法保存。请将物品移回店内再按 " + key + "。",
                "Items in a temporary area are not saved. Move them back, then press " + key + ".",
                "Предметы во временной зоне не сохраняются. Верните их в магазин и нажмите " + key + ".");
        }

        internal static string Dragging()
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("请结束物品拖动后再存档。",
                    "Release the dragged item before saving.",
                    "Отпустите перетаскиваемый предмет перед сохранением.");
            string key = SaveKey.Name();
            return T("请结束物品拖动后再按 " + key + "。", "Release the dragged item, then press " + key + ".", "Отпустите перетаскиваемый предмет и нажмите " + key + ".");
        }

        internal static string OutsideStore()
        {
            return T("在店外不能存档。", "Can't save outside the store.", "Вне магазина сохраняться нельзя.");
        }

        internal static string GameOver()
        {
            return T("游戏已结束，不能存档。", "Can't save after game over.", "Игра окончена, сохраниться нельзя.");
        }

        internal static string Failed()
        {
            return T("存档失败，详见 Player.log。", "Save failed, see Player.log.", "Сохранить не удалось, подробности в Player.log.");
        }

        internal static string HighlightConflict()
        {
            string key = SaveKey.Name();
            return T("“客户需求高亮”Mod 也用 " + key + "，高亮同时被切换，可在选项“按键绑定”中改键。",
                "Client Demand Highlight also uses " + key + ", so its highlight toggled too. Change a key under Key Binds.",
                "Client Demand Highlight тоже использует " + key + ", подсветка переключилась. Смените клавишу в разделе «Назначение клавиш».");
        }

        internal static string FellBack()
        {
            return T("无法恢复顾客快照，详见 Player.log。\n将按类别重新生成顾客，柜台顾客回到队首，对话重新开始。",
                "Could not restore the snapshot. See Player.log.\nCustomers are recreated by type. The counter customer rejoins the queue first.",
                "Снимок не восстановлен. Подробности в Player.log.\nКлиенты создаются заново. Клиент у прилавка вернётся в начало очереди.");
        }

        internal static string MissingCustomers(int count)
        {
            return T("有 " + count + " 位排队顾客没能恢复，详见 Player.log。其余顾客已按种类重新生成。",
                count + " waiting customer(s) could not be restored. See Player.log. The others were recreated by type.",
                "Не удалось восстановить клиентов в очереди: " + count + ". Подробности в Player.log. Остальные созданы заново.");
        }

        internal static string CustomerName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            if (name.IndexOf('<') >= 0)
                name = System.Text.RegularExpressions.Regex.Replace(name, "<[^<>]*>|[<>]", "");
            // The game resolves [g:male|female] only when the customer reaches the counter.
            if (name.IndexOf('[') >= 0)
                name = System.Text.RegularExpressions.Regex.Replace(name, @"\[[a-z]+:([^|\]]*)\|[^\]]*\]", "$1");
            name = name.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (name.Length <= 32) return name;
            return name.Substring(0, char.IsHighSurrogate(name[31]) ? 31 : 32) + "…";
        }

        internal static string QueueNotStorable(List<CustomerQueue.Required> customers, SavePreviewData last)
        {
            var zh = new List<string>();
            var other = new List<string>();
            foreach (var customer in customers)
            {
                string n = customer.Position.ToString(CultureInfo.InvariantCulture);
                string name = customer.Name;
                zh.Add("第 " + n + " 位" + (name == "" ? "" : "（" + name + "）"));
                other.Add(n + (name == "" ? "" : " (" + name + ")"));
            }
            bool one = customers.Count == 1;
            string places = string.Join(", ", other.ToArray());
            string key = SaveKey.Trigger == UnityEngine.KeyCode.None ? null : SaveKey.Name();
            return T("排队的顾客中" + string.Join("、", zh.ToArray()) + "的数据无法保存，详见 Player.log。请在"
                    + (one ? "这位顾客" : "这几位顾客") + "离开后再" + (key == null ? "存档。" : "按 " + key + "。"),
                (one ? "Waiting customer no. " : "Waiting customers no. ") + places + " can't be stored in the save (see Player.log). "
                    + (key == null ? "Save after they have visited." : "Press " + key + " after " + (one ? "this customer has" : "these customers have") + " visited."),
                (one ? "Клиента под номером " : "Клиентов под номерами ") + places + " в очереди нельзя сохранить (подробности в Player.log). "
                    + (key == null ? "Сохранитесь после " + (one ? "его визита." : "их визитов.")
                        : "Нажмите " + key + ", когда " + (one ? "он побывает" : "они побывают") + " у прилавка.")) + ReturnPoint(last);
        }

        internal static string CustomerPresent(SavePreviewData last)
        {
            if (SaveKey.Trigger == UnityEngine.KeyCode.None)
                return T("顾客在柜台时，普通 F5 存档无法保存。请在顾客离开后再存档。",
                    "Can't save while a customer is at the counter. Save after they leave.",
                    "Нельзя сохраниться, пока у прилавка клиент. Сохранитесь после того, как он уйдёт.") + ReturnPoint(last);
            string key = SaveKey.Name();
            return T("顾客在柜台时，普通 F5 存档无法保存。请在顾客离开后再按 " + key + "。",
                "Can't save while a customer is at the counter. Press " + key + " after they leave.",
                "Нельзя сохраниться, пока у прилавка клиент. Нажмите " + key + ", когда он уйдёт.") + ReturnPoint(last);
        }

        // The row in the Key Binds section of the game options.
        internal static string KeyOptionLabel()
        {
            return T("附加存档键（F5 存档 Mod）", "Extra save key (F5 Quick Save)", "Доп. клавиша сохранения (F5 Quick Save)");
        }

        // The entry in this mod's settings window in the Mods panel.
        internal static string KeySettingLabel()
        {
            return T("附加存档键", "Extra save key", "Доп. клавиша сохранения");
        }

        internal static string SaveKeyTooltip()
        {
            return T("本 Mod 已接管游戏自带的存档键。这里可以另设一个存档键。默认选择“无”，仅使用游戏的存档键。",
                "F5 Quick Save handles the game's save key. You can assign an extra save key here. The default, None, leaves only the game's key active.",
                "F5 Quick Save обрабатывает нажатие игровой клавиши сохранения. Здесь можно назначить ещё одну клавишу. По умолчанию выбрано «Нет», и действует только игровая клавиша.");
        }

        internal static string KeySettingTooltip()
        {
            return T("选“无”可停用此快捷键。也可以在游戏选项的“按键绑定”中修改或清除。",
                "Select \"None\" to disable this shortcut. Can also be changed or cleared under Key Binds in the game options.",
                "Выберите «Нет», чтобы отключить клавишу. Также можно изменить или очистить в «Назначении клавиш» в настройках игры.");
        }

        internal static string LoadKeyOptionLabel()
        {
            return T("快速读档（F5 存档 Mod）", "Quick load (F5 Quick Save mod)", "Быстрая загрузка (мод F5 Quick Save)");
        }

        internal static string LoadKeySettingLabel()
        {
            return T("读档键", "Load key", "Клавиша загрузки");
        }

        internal static string F5LoadKeyOptionLabel()
        {
            return T("读取 F5 存档（F5 存档 Mod）", "Load F5 save (F5 Quick Save mod)", "Загрузка сохранения F5 (мод F5 Quick Save)");
        }

        internal static string F5LoadKeySettingLabel()
        {
            return T("读 F5 存档键", "F5 save load key", "Клавиша загрузки сохранения F5");
        }

        internal static string NoF5Save()
        {
            return T("本局暂无 F5 记录。旧存档请先在读档界面展开对局。", "No F5 record. For older saves, expand this run in Load Game.", "Нет записей F5. Раскройте старую игру в меню загрузки.");
        }

        internal static string AlwaysHighlightConflict()
        {
            string key = F5LoadKey.Name();
            return T("“Always Highlight”Mod 也用 " + key + "，可在选项“按键绑定”中更换本 Mod 的键。",
                "Always Highlight also uses " + key + ". Change this mod's key under Key Binds.",
                "Always Highlight тоже использует " + key + ". Смените клавишу этого мода в разделе «Назначение клавиш».");
        }

        // The notification shows one text and keeps it on one line while it has no line break, so a second sentence follows the
        // first on that line.
        internal static string SameLine(string first, string second)
        {
            bool ended = first.EndsWith("。", StringComparison.Ordinal) || first.EndsWith(".", StringComparison.Ordinal);
            string other = first + (ended ? " " : ". ") + second;
            return T(first + (ended ? "" : "。") + second, other, other);
        }

        internal static string NothingToLoad()
        {
            return T("没有可以读取的存档。", "There is no save to load.", "Нет сохранения для загрузки.");
        }
    }
}
