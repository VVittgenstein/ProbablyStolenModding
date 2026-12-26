using System.Globalization;

namespace F5ForceSave
{
    internal static class MigrationText
    {
        internal static string Label()
        {
            return Text.T(
                "迁移旧存档（实验性）",
                "Migrate old saves (experimental)",
                "Перенос старых сохранений (эксперимент)");
        }

        internal static string OpenButton()
        {
            return Text.T(
                "查看说明",
                "View details",
                "Подробнее");
        }

        internal static string Title()
        {
            return Label();
        }

        internal static string Tooltip() { return Purpose() + "\n" + Reason() + "\n" + Experimental() + "\n" + Limits(); }
        internal static string Purpose()
        {
            return Text.T("逐份核对旧存档中的 F5 数据，补回读档列表中的 | F5 标签和可恢复的第二行详情，供读取最近 F5 存档时查找。",
                "Check saves for F5 data and restore the | F5 label, available details and the link to the most recent F5 save.",
                "Проверить данные F5 в сохранениях, восстановить метки | F5 и доступные сведения для загрузки последнего сохранения F5.");
        }
        internal static string Reason()
        {
            return Text.T("F5 存档 1.8.0 和加强版 0.7.0 之前的时间表容量有限，部分版本没有时间表。游戏重建索引时也可能丢失标记。",
                "Before F5 Quick Save 1.8.0 and Plus 0.7.0 the timestamp list was limited or absent. Rebuilding the game index can also remove marks.",
                "До F5 Quick Save 1.8.0 и Plus 0.7.0 список меток был ограничен или отсутствовал. При восстановлении индекса метки тоже могут исчезнуть.");
        }
        internal static string Experimental()
        {
            return Text.T("此实验性迁移使用游戏的预加载接口，仅将核实结果写入 Mod 数据目录。存档和游戏索引保持原样。可取消并再次运行，已写入的结果会保留。",
                "This experimental migration uses the game preload API. Only the mod data folder is updated. Save files and the game index stay unchanged. Cancel at any time and run again. Completed updates are kept.",
                "Экспериментальный перенос использует предварительную загрузку игры. Меняются только данные мода. Сохранения и индекс игры остаются прежними. Можно отменить и повторить. Записанные результаты сохранятся.");
        }
        internal static string Limits()
        {
            return Text.T("请先在读档界面逐一展开要迁移的对局。扫描包括各局最新存档和已列出的历史存档。无法核实天数或店铺状态的存档将跳过。",
                "First expand the runs in Load Game. The scan checks each latest save and previously listed history. Saves with unverified day or shop state are skipped.",
                "Сначала раскройте нужные игры в меню загрузки. Проверяются последние записи и показанная история. Записи без подтверждения дня или состояния магазина пропускаются.");
        }

        internal static string StartButton()
        {
            return Text.T(
                "开始迁移",
                "Start migration",
                "Начать перенос");
        }

        internal static string CloseButton()
        {
            return Text.T(
                "关闭",
                "Close",
                "Закрыть");
        }

        internal static string Status(int done, int total, int updated, int failed)
        {
            string counts = done + " / " + total;
            return Text.T("已检查 " + counts + "，已更新 " + updated + "，失败 " + failed + "。",
                "Checked " + counts + ". Updated " + updated + ". Failed " + failed + ".",
                "Проверено " + counts + ". Обновлено " + updated + ". Ошибок " + failed + ".");
        }
        internal static string Completed()
        {
            return Text.T("扫描结束。重新打开读档界面即可查看。", "Scan complete. Reopen Load Game to see the results.", "Проверка завершена. Откройте меню загрузки заново.");
        }
    }
}
