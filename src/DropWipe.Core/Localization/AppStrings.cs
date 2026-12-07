using System.Globalization;
using DropWipe.Core.Drives;
using DropWipe.Core.Jobs;

namespace DropWipe.Core.Localization;

public enum AppLanguage
{
    System = 0,
    Korean = 1,
    English = 2,
    ChineseSimplified = 3,
    ChineseTraditional = 4,
    Japanese = 5,
    German = 6
}

public static class AppLocalizer
{
    private static AppLanguage _preference = AppLanguage.System;
    private static AppLanguage _resolved = Resolve(AppLanguage.System);

    public static event EventHandler? LanguageChanged;

    public static AppLanguage Preference => _preference;
    public static AppLanguage Current => _resolved;

    public static void SetLanguage(AppLanguage preference)
    {
        _preference = preference;
        _resolved = Resolve(preference);
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static AppLanguage Resolve(AppLanguage preference, CultureInfo? uiCulture = null)
    {
        if (preference != AppLanguage.System)
            return preference;

        CultureInfo culture = uiCulture ?? CultureInfo.CurrentUICulture;
        string name = culture.Name;
        string twoLetter = culture.TwoLetterISOLanguageName;

        if (string.Equals(twoLetter, "ko", StringComparison.OrdinalIgnoreCase))
            return AppLanguage.Korean;
        if (string.Equals(twoLetter, "ja", StringComparison.OrdinalIgnoreCase))
            return AppLanguage.Japanese;
        if (string.Equals(twoLetter, "de", StringComparison.OrdinalIgnoreCase))
            return AppLanguage.German;
        if (string.Equals(twoLetter, "zh", StringComparison.OrdinalIgnoreCase))
        {
            if (name.Contains("Hant", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase))
            {
                return AppLanguage.ChineseTraditional;
            }
            return AppLanguage.ChineseSimplified;
        }

        return AppLanguage.English;
    }

    public static string T(string ko, string en, string zhHans, string zhHant, string ja, string de) => Current switch
    {
        AppLanguage.Korean => ko,
        AppLanguage.ChineseSimplified => zhHans,
        AppLanguage.ChineseTraditional => zhHant,
        AppLanguage.Japanese => ja,
        AppLanguage.German => de,
        _ => en
    };

    public static string GetAlgorithmDisplayName(string id) => id.ToLowerInvariant() switch
    {
        "zero1" => T("빠른 삭제 (0 채우기)", "Quick Wipe (Zero Fill)", "快速擦除 (填零)", "快速抹除 (填零)", "クイック消去 (0 埋め)", "Schnelllöschung (Nullen)"),
        "rand1" => T("난수 1회", "Random 1-Pass", "随机 1 次", "隨機 1 次", "乱数 1回", "Zufallszahlen 1x"),
        "rand1v" => T("난수 1회 + 빠른 샘플 검증", "Random 1-Pass + Fast Sample Verify", "随机 1 次 + 快速抽样验证", "隨機 1 次 + 快速抽樣驗證", "乱数 1回 + 高速サンプル検証", "Zufall 1x + Stichprobenprüfung"),
        "dod3" => "DoD 5220.22-M",
        "sch7" => T("7회 (Schneier)", "7-Pass (Schneier)", "7 次 (Schneier)", "7 次 (Schneier)", "7回 (Schneier)", "7x (Schneier)"),
        "gut35" => T("Gutmann 35회", "Gutmann 35-Pass", "Gutmann 35 次", "Gutmann 35 次", "Gutmann 35回", "Gutmann 35x"),
        _ => id
    };

    public static string GetAlgorithmShortName(string id) => id.ToLowerInvariant() switch
    {
        "zero1" => T("0 채우기 1회", "Zero Fill 1-Pass", "填零 1 次", "填零 1 次", "0 埋め 1回", "Nullen 1x"),
        "rand1" => T("난수 1회", "Random 1-Pass", "随机 1 次", "隨機 1 次", "乱数 1回", "Zufallszahlen 1x"),
        "rand1v" => T("난수 1회 + 샘플 검증", "Random 1-Pass + Sample Verify", "随机 1 次 + 抽样验证", "隨機 1 次 + 抽樣驗證", "乱数 1回 + サンプル検証", "Zufall + Stichprobe"),
        "dod3" => T("DoD 3회", "DoD 3-Pass", "DoD 3 次", "DoD 3 次", "DoD 3回", "DoD 3x"),
        "sch7" => T("Schneier 7회", "Schneier 7-Pass", "Schneier 7 次", "Schneier 7 次", "Schneier 7回", "Schneier 7x"),
        "gut35" => T("Gutmann 35회", "Gutmann 35-Pass", "Gutmann 35 次", "Gutmann 35 次", "Gutmann 35回", "Gutmann 35x"),
        _ => id
    };

    public static string GetAlgorithmSummary(string id, int passCount)
    {
        string passes = T($"{passCount}회", $"{passCount}-Pass", $"{passCount} 次", $"{passCount} 次", $"{passCount}回", $"{passCount}x");
        string speed = id.ToLowerInvariant() switch
        {
            "zero1" or "rand1" => T("1배", "1x", "1x", "1x", "1倍", "1x"),
            "rand1v" => T("약 1.1배", "~1.1x", "约 1.1x", "約 1.1x", "約 1.1倍", "~1,1x"),
            "dod3" => T("약 4배", "~4x", "约 4x", "約 4x", "約 4倍", "~4x"),
            "sch7" => T("7배", "7x", "7x", "7x", "7倍", "7x"),
            "gut35" => T("35배", "35x", "35x", "35x", "35倍", "35x"),
            _ => T("1배", "1x", "1x", "1x", "1倍", "1x")
        };
        return $"{passes} · {speed}";
    }

    public static string GetFailureMessage(FailureReason reason) => reason switch
    {
        FailureReason.InUse => T("다른 프로그램이 사용 중입니다", "In use by another program", "正被其他程序使用", "正被其他程式使用", "他のプログラムが使用中です", "Wird von einem anderen Programm verwendet"),
        FailureReason.AccessDenied => T("이 파일을 지울 권한이 없습니다", "Permission denied", "没有权限删除此文件", "沒有權限刪除此檔案", "削除する権限がありません", "Keine Berechtigung zum Löschen"),
        FailureReason.ProtectedPath => T("시스템 폴더는 삭제할 수 없습니다", "Protected system folder cannot be deleted", "无法删除受保护的系统文件夹", "無法刪除受保護的系統資料夾", "システムフォルダは削除できません", "Geschützter Systemordner kann nicht gelöscht werden"),
        FailureReason.HardLink => T("다른 이름과 내용을 공유하는 파일이라 건너뛰었습니다", "Skipped (shared hard link)", "已跳过（共享硬链接文件）", "已略過（共用硬連結檔案）", "ハードリンクのためスキップしました", "Übersprungen (geteilter Hardlink)"),
        FailureReason.VerificationFailed => T("덮어쓴 내용을 확인하지 못했습니다", "Overwrite verification failed", "覆写内容校验失败", "覆寫內容驗證失敗", "上書き内容の検証に失敗しました", "Überprüfung fehlgeschlagen"),
        FailureReason.DiskError => T("디스크에 쓰지 못했습니다", "Failed to write to disk", "写入磁盘失败", "寫入磁碟失敗", "ディスクへの書き込みに失敗しました", "Schreibfehler auf dem Datenträger"),
        FailureReason.NotGuaranteed => T("지웠지만 원래 자리가 남았을 수 있습니다", "Deleted, but original blocks may remain", "已删除，但原始数据块可能仍保留", "已刪除，但原始資料區塊可能仍保留", "削除されましたが元の領域が残っている可能性があります", "Gelöscht, aber ursprüngliche Blöcke könnten verbleiben"),
        FailureReason.CloudPlaceholder => T("클라우드 사본은 남음", "Deleted locally; cloud copy remains", "仅删除本地，云端副本仍保留", "僅刪除本機，雲端複本仍保留", "ローカルのみ削除（クラウド上のコピーは残ります）", "Lokal gelöscht; Cloud-Kopie bleibt erhalten"),
        FailureReason.QuotaLimited => T("사용자 디스크 할당량까지만 처리했습니다", "Processed up to user disk quota", "仅处理至用户磁盘配额上限", "僅處理至使用者磁碟配額上限", "ユーザーディスククォータまで処理しました", "Bis zum Benutzerkontingent verarbeitet"),
        FailureReason.NotFound => T("대상 경로를 찾을 수 없습니다", "Target path not found", "找不到目标路径", "找不到目標路徑", "対象パスが見つかりません", "Zielpfad nicht gefunden"),
        _ => T("알 수 없는 오류입니다", "Unknown error", "未知错误", "未知錯誤", "不明なエラーです", "Unbekannter Fehler")
    };

    public static string GetDefaultVolumeLabel() =>
        T("로컬 디스크", "Local Disk", "本地磁盘", "本機磁碟", "ローカル ディスク", "Lokaler Datenträger");

    public static string GetMediaTypeLabel(DriveMediaType mediaType) => mediaType switch
    {
        DriveMediaType.Ssd => "SSD",
        DriveMediaType.Hdd => "HDD",
        DriveMediaType.Usb => "USB",
        _ => T("디스크", "Disk", "磁盘", "磁碟", "ディスク", "Datenträger")
    };
}

