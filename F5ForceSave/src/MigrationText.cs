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

        internal static string TooltipBase()
        {
            return Text.T(
                "实验性一次性扫描。旧版记录不全或索引重建可能导致 F5 标记缺失。逐份核对并补回标记和可还原的详情。可取消，只更新索引。",
                "Experimental one-time scan. Older versions kept incomplete records, and rebuilding the index can remove F5 marks. Check each save and restore missing marks and available details. You can cancel. Only the index changes.",
                "Экспериментальная разовая проверка. Старые версии вели неполные записи, а при перестроении индекса метки F5 могут пропасть. Можно восстановить метки и доступные сведения. Проверку можно отменить. Меняется только индекс.");
        }

        internal static string PlusButton()
        {
            return Text.T(
                "由加强版处理",
                "Managed by Plus",
                "Управляет Plus");
        }

        internal static string PlusNote()
        {
            return Text.T(
                "两个版本同时启用时，请在 F5 存档加强版设置中执行迁移。",
                "Both versions are enabled. Run migration in the F5 Quick Save Plus settings.",
                "Включены обе версии. Запустите перенос в настройках F5 Quick Save Plus.");
        }

        internal static string ForceButton()
        {
            return Text.T(
                "由普通版处理",
                "Managed by F5 Quick Save",
                "Управляет F5 Quick Save");
        }

        internal static string ForceNote()
        {
            return Text.T(
                "当前由普通版处理存档。请在 F5 存档设置中执行迁移。",
                "F5 Quick Save is handling saves. Run migration in its settings.",
                "Сохранениями управляет F5 Quick Save. Запустите перенос в его настройках.");
        }

        internal static string Purpose()
        {
            return Text.T(
                "手动扫描所有存档位的最新存档和历史存档，核对存档内的 F5 数据，在读档界面补回“| F5”标记和可还原的第二行店铺详情。已有标记但缺少详情的存档也会检查。",
                "Scan the latest save and history in every slot. The scan checks the F5 data in each save and restores the “| F5” mark and available shop details on the second line of the Load Game screen. It also checks marked saves with missing details.",
                "Проверка охватывает последнее сохранение и историю каждого слота. По данным F5 внутри сохранений она восстанавливает метку «| F5» и доступные сведения о магазине во второй строке на экране загрузки. Сохранения с меткой, но без сведений тоже проверяются.");
        }

        internal static string Reason()
        {
            return Text.T(
                "普通版 1.8.0 和加强版 0.7.0 之前的版本没有记录保存时间表，或只保留有限条记录。重建索引也会丢失时间戳中不足一秒的部分，导致 F5 标记消失。",
                "Before F5 Quick Save 1.8.0 and Plus 0.7.0, the mods kept either no list of save times or a limited one. Rebuilding the index also removes the fraction of a second that carries the F5 mark.",
                "До F5 Quick Save 1.8.0 и Plus 0.7.0 список времени сохранений не вёлся или имел ограниченный размер. При перестроении индекса также теряются доли секунды, в которых хранится метка F5.");
        }

        internal static string Experimental()
        {
            return Text.T(
                "这是实验性的一次性迁移。点击开始后会通过游戏的公开预加载接口逐份读取存档，显示进度，期间可以取消。只更新索引 saves_index.es3，存档本体文件保持原样。",
                "This is an experimental one-time migration. Start it manually to read saves one at a time through the game’s public preload API. You can track progress and cancel. Only saves_index.es3 is updated. The save files stay unchanged.",
                "Это экспериментальный разовый перенос. Запустите его вручную. Игра по очереди прочитает сохранения через открытый интерфейс предварительной загрузки. Видны ход проверки и кнопка отмены. Обновляется только индекс saves_index.es3. Файлы сохранений остаются без изменений.");
        }

        internal static string Limits()
        {
            return Text.T(
                "无法核实天数或状态的存档将保留原样。扫描时取消不会写入。写入时取消会保留已写入的标记，可再次运行补齐详情。",
                "Saves whose day or shop state cannot be verified are skipped. Cancelling during the scan writes nothing. If you cancel during writing, saved marks remain. Run again to fill in missing details.",
                "Если день или состояние магазина проверить не удастся, сохранение останется без изменений. Отмена при проверке ничего не запишет. При отмене во время записи уже добавленные метки сохранятся. Запустите перенос ещё раз, чтобы дополнить сведения.");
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

        internal static string Busy()
        {
            return Text.T(
                "当前无法迁移。请等待存档、读档或界面切换结束后再试。",
                "Migration is unavailable. Wait for saving, loading or the screen transition to finish and try again.",
                "Перенос сейчас недоступен. Дождитесь завершения сохранения, загрузки или смены экрана и повторите попытку.");
        }

        internal static string Unavailable()
        {
            return Text.T(
                "当前游戏环境无法安全预读存档。迁移未启动。",
                "Saves cannot be preloaded safely in this session. Migration did not start.",
                "В этом сеансе безопасная предварительная загрузка недоступна. Перенос не запущен.");
        }

        internal static string Enumerating(int done,int total)
        {
            return string.Format(CultureInfo.InvariantCulture, Text.T(
                "已检查存档位 {0} / {1}",
                "Slots listed {0} / {1}",
                "Проверено слотов {0} / {1}"), done, total);
        }

        internal static string Scanning(int count,int total,int slot)
        {
            return string.Format(CultureInfo.InvariantCulture, Text.T(
                "已核对 {0} / {1} 份，存档位 {2}",
                "Saves checked {0} / {1} · Slot {2}",
                "Проверено сохранений {0} / {1} · Слот {2}"), count, total, slot);
        }

        internal static string Validating()
        {
            return Text.T(
                "正在复核索引和时间戳",
                "Checking the index and timestamps",
                "Проверка индекса и времени сохранений");
        }

        internal static string Writing(int done,int total)
        {
            return string.Format(CultureInfo.InvariantCulture, Text.T(
                "已写入索引项 {0} / {1}",
                "Index entries written {0} / {1}",
                "Записано записей индекса {0} / {1}"), done, total);
        }

        internal static string Completed()
        {
            return Text.T(
                "迁移完成",
                "Migration complete",
                "Перенос завершён");
        }

        internal static string Cancelled()
        {
            return Text.T(
                "迁移已取消",
                "Migration cancelled",
                "Перенос отменён");
        }

        internal static string Interrupted()
        {
            return Text.T(
                "迁移已中止",
                "Migration interrupted",
                "Перенос прерван");
        }

        internal static string Summary(int count,int total,int marks,int details)
        {
            return string.Format(CultureInfo.InvariantCulture, Text.T(
                "已核对 {0} / {1} 份。补回标记 {2} 份，补齐详情 {3} 条。",
                "Saves checked {0} / {1}. Marks added {2}. Detail records added {3}.",
                "Проверено сохранений {0} / {1}. Добавлено меток {2}. Добавлено записей со сведениями {3}."), count, total, marks, details);
        }

        internal static string Skipped(int skipped,int conflict,int failed,int complete)
        {
            return string.Format(CultureInfo.InvariantCulture, Text.T(
                "证据不足或不符 {0} 份，时间冲突 {1} 份，读写失败 {2} 次，已有完整记录 {3} 份。",
                "Insufficient or mismatched data {0}. Time conflicts {1}. Read or write failures {2}. Already complete {3}.",
                "Недостаточно данных или есть расхождения {0}. Совпадения времени {1}. Ошибки чтения или записи {2}. Полных записей до проверки {3}."), skipped, conflict, failed, complete);
        }

        internal static string NoCandidates()
        {
            return Text.T(
                "没有需要核对的存档。",
                "No saves need checking.",
                "Нет сохранений для проверки.");
        }

        internal static string IndexProblem()
        {
            return Text.T(
                "索引不完整、已改变或写入无法确认。请检查存档列表后重试。",
                "The index is incomplete, has changed or could not be verified after writing. Check the save list and try again.",
                "Индекс неполон, изменился или запись не удалось подтвердить. Проверьте список сохранений и повторите попытку.");
        }

        internal static string Partial()
        {
            return Text.T(
                "已写入的标记会保留。再次运行可补齐缺失的详情。",
                "Marks already written are kept. Run again to restore missing details.",
                "Записанные метки сохранятся. Повторный запуск дополнит недостающие сведения.");
        }

        internal static string Reopen()
        {
            return Text.T(
                "请关闭并重新打开读档界面以查看更新。",
                "Close and reopen the Load Game screen to see the changes.",
                "Закройте и снова откройте экран загрузки, чтобы увидеть изменения.");
        }

        internal static string Tooltip()
        {
            return TooltipBase() + (QuickHistory.HandledByPlus() ? "\n" + PlusNote() : "");
        }
    }
}
