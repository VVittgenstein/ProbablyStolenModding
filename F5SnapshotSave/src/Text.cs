using System;

namespace F5SnapshotSave
{
    internal static class Text
    {
        private static string T(string zh, string en, string ru)
        {
            var locale = ModHelper.GetCurrentLocale();
            string code = locale == null ? null : locale.Identifier.Code;
            if (code != null && code.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return zh;
            if (code != null && code.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) return ru;
            return en;
        }

        internal static string Title => T(
            "F5 存档加强版已并入 F5 存档",
            "F5 Quick Save Plus has merged into F5 Quick Save",
            "Функции F5 Quick Save Plus теперь в F5 Quick Save");

        internal static string Body(bool available, string page)
        {
            if (available)
                return T(
                    "F5 存档已启用。加强版现在只显示这条提醒。\n\n“顾客快照”默认关闭。点击下方按钮可开启快照，并用加强版的原设置替换 F5 存档中的对应设置。要保留当前设置，请在 F5 存档的设置中手动开启“顾客快照”。\n\n开启后即可退订加强版。",
                    "F5 Quick Save is active. Plus now only shows this notice.\n\nCustomer snapshots are off by default. The button below enables them and replaces matching settings in F5 Quick Save with your Plus settings. To keep your current settings, enable customer snapshots manually in F5 Quick Save settings.\n\nYou can then unsubscribe from Plus.",
                    "F5 Quick Save включён. Plus теперь только показывает это уведомление.\n\nПо умолчанию снимки клиентов отключены. Кнопка ниже включит их и заменит соответствующие настройки F5 Quick Save настройками Plus. Чтобы сохранить текущие настройки, включите снимки вручную в настройках F5 Quick Save.\n\nЗатем можно отписаться от Plus.");

            return T(
                "加强版现在只显示这条提醒。请在创意工坊订阅 F5 存档，或将其更新到 2.0.0 或更高版本。\n\n在主菜单的 Mod 面板中启用 F5 存档，重启游戏后在该 Mod 的设置中开启“顾客快照”。随后即可退订加强版。",
                "Plus now only shows this notice. Subscribe to F5 Quick Save on the Steam Workshop or update it to version 2.0.0 or later.\n\nEnable F5 Quick Save in the Mods panel, restart the game and turn on customer snapshots in its settings. You can then unsubscribe from Plus.",
                "Plus теперь только показывает это уведомление. Подпишитесь на F5 Quick Save в мастерской Steam или обновите его до версии 2.0.0 или новее.\n\nВключите F5 Quick Save в меню модов, перезапустите игру и включите снимки клиентов в настройках мода. Затем можно отписаться от Plus.")
                + "\n\n" + page;
        }

        internal static string Enable => T("开启快照并导入原设置", "Enable snapshots and import settings", "Включить и перенести настройки");
        internal static string Copy => T("复制工坊网址", "Copy Workshop link", "Скопировать ссылку");
        internal static string Dismiss => T("不再提醒", "Don't remind me again", "Больше не напоминать");
        internal static string Close => T("关闭", "Close", "Закрыть");
        internal static string Applied => T(
            "已开启顾客快照并导入可用的原设置。现在可以退订加强版。",
            "Customer snapshots are on. Available Plus settings were imported. You can now unsubscribe from Plus.",
            "Снимки клиентов включены. Доступные настройки Plus перенесены. Теперь можно отписаться от Plus.");
        internal static string ApplyFailed => T(
            "未能自动开启快照。请在 F5 存档的设置中手动开启“顾客快照”。",
            "Could not enable snapshots here. Turn them on manually in F5 Quick Save settings.",
            "Не удалось включить снимки клиентов. Включите их вручную в настройках F5 Quick Save.");
        internal static string Copied => T("已复制工坊网址。", "Workshop link copied.", "Ссылка скопирована.");
        internal static string CopyFailed => T("未能复制工坊网址。", "Could not copy the link.", "Не удалось скопировать ссылку.");
        internal static string DismissFailed => T(
            "未能保存“不再提醒”设置。下次启动游戏时仍会显示提醒。",
            "Could not save your preference. The notice will appear again next time.",
            "Не удалось сохранить настройку. Уведомление появится при следующем запуске.");
    }
}
