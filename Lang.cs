using System.Windows;

namespace ABAShortcut;

/// <summary>English and Arabic texts. The windows read them as resources, so switching is immediate.</summary>
public static class Lang
{
    public static string Current { get; private set; } = "en";
    public static bool Arabic => Current == "ar";

    static readonly Dictionary<string, (string En, string Ar)> Texts = new()
    {
        ["nav.shortcuts"] = ("Shortcuts", "الاختصارات"),
        ["nav.settings"] = ("Settings", "الإعدادات"),
        ["quit"] = ("Quit ABA Shortcut", "إغلاق البرنامج"),
        ["version"] = ("Version {0}", "الإصدار {0}"),
        ["state.on"] = ("Type a shortcut in any app and it turns into your text.", "اكتب الاختصار في أي برنامج ليتحول إلى نصك."),
        ["state.off"] = ("Paused. Turn shortcuts on in Settings.", "متوقف. شغّل الاختصارات من الإعدادات."),
        ["new"] = ("New shortcut", "اختصار جديد"),
        ["edit.title"] = ("Edit shortcut", "تعديل الاختصار"),
        ["field.key"] = ("Shortcut", "الاختصار"),
        ["field.text"] = ("Text", "النص"),
        ["save"] = ("Save", "حفظ"),
        ["clear"] = ("Clear", "مسح"),
        ["saved"] = ("Saved.", "تم الحفظ."),
        ["tip.bold"] = ("Bold", "عريض"),
        ["tip.italic"] = ("Italic", "مائل"),
        ["tip.underline"] = ("Underline", "تسطير"),
        ["tip.bullets"] = ("Bullet list", "قائمة نقطية"),
        ["tip.numbers"] = ("Numbered list", "قائمة مرقمة"),
        ["tip.left"] = ("Align to the start", "محاذاة للبداية"),
        ["tip.center"] = ("Center", "توسيط"),
        ["tip.right"] = ("Align to the end", "محاذاة للنهاية"),
        ["tip.direction"] = ("Switch right-to-left", "تبديل اتجاه الكتابة"),
        ["tip.size"] = ("Text size", "حجم الخط"),
        ["tip.color"] = ("Text color", "لون الخط"),
        ["link"] = ("Link", "رابط"),
        ["link.add"] = ("Add link", "إضافة الرابط"),
        ["link.bad"] = ("Select some text on one line, then enter a web or mailto: address.", "حدد نصاً في سطر واحد ثم اكتب عنوان موقع أو mailto:."),
        ["plain"] = ("Remove formatting", "إزالة التنسيق"),
        ["insert"] = ("Insert:", "إدراج:"),
        ["ins.date"] = ("Date", "التاريخ"),
        ["ins.time"] = ("Time", "الوقت"),
        ["ins.clipboard"] = ("Clipboard", "الحافظة"),
        ["ins.cursor"] = ("Cursor position", "موضع المؤشر"),
        ["search"] = ("Search your shortcuts", "ابحث في اختصاراتك"),
        ["edit"] = ("Edit", "تعديل"),
        ["copy"] = ("Duplicate", "نسخ"),
        ["delete"] = ("Delete", "حذف"),
        ["delete.ask"] = ("Delete {0}?", "حذف {0}؟"),
        ["formatted"] = ("Formatted", "منسق"),
        ["none"] = ("No shortcuts yet. Add one above.", "لا توجد اختصارات بعد. أضف واحداً بالأعلى."),
        ["nomatch"] = ("Nothing matches your search.", "لا توجد نتائج."),
        ["bad.empty"] = ("Write the shortcut, for example hello.", "اكتب الاختصار، مثلاً hello."),
        ["bad.long"] = ("The shortcut can be up to 40 characters.", "الاختصار لا يتجاوز 40 حرفاً."),
        ["bad.space"] = ("The shortcut can't contain spaces.", "الاختصار لا يقبل المسافات."),
        ["bad.text"] = ("Write the text the shortcut should turn into.", "اكتب النص الذي سيظهر."),
        ["bad.textLong"] = ("The text can be up to 5000 characters.", "النص لا يتجاوز 5000 حرف."),
        ["bad.clash"] = ("This clashes with {0}, so one of them could never be typed. Choose another.", "هذا يتعارض مع {0}. اختر اختصاراً آخر."),
        ["bad.prefix"] = ("Use 1 to 5 characters without spaces.", "استخدم من حرف إلى 5 أحرف بدون مسافات."),
        ["bad.prefixClash"] = ("With this sign some of your shortcuts would clash. Choose another.", "هذا الرمز يسبب تعارضاً بين اختصاراتك. اختر غيره."),
        ["save.failed"] = ("Your shortcuts couldn't be saved. Check that the folder isn't read-only.", "تعذر الحفظ. تأكد أن المجلد ليس للقراءة فقط."),
        ["language"] = ("Language", "اللغة"),
        ["prefix"] = ("Shortcut sign", "رمز الاختصار"),
        ["prefix.hint"] = ("What you type before every shortcut.", "ما تكتبه قبل كل اختصار."),
        ["apply"] = ("Apply", "تطبيق"),
        ["general"] = ("General", "عام"),
        ["working"] = ("Shortcuts are working", "الاختصارات تعمل"),
        ["startup"] = ("Start with Windows", "التشغيل مع ويندوز"),
        ["undo"] = ("Backspace right after a replacement brings back what you typed", "زر المسح بعد الاستبدال مباشرة يعيد ما كتبته"),
        ["sound"] = ("Play a sound when text is replaced", "تشغيل صوت عند الاستبدال"),
        ["excluded"] = ("Turn off in these programs", "إيقاف الاختصارات في هذه البرامج"),
        ["excluded.hint"] = ("Program names separated by commas, for example: notepad, KeePass", "أسماء البرامج مفصولة بفواصل، مثلاً: notepad, KeePass"),
        ["backup"] = ("Backup", "النسخ الاحتياطي"),
        ["backup.hint"] = ("Save your shortcuts to a file, or bring them to another PC.", "احفظ اختصاراتك في ملف أو انقلها لجهاز آخر."),
        ["export"] = ("Export", "تصدير"),
        ["import"] = ("Import", "استيراد"),
        ["exported"] = ("Saved {0} shortcut(s).", "تم حفظ {0} اختصار."),
        ["imported"] = ("Added {0} shortcut(s). Skipped {1} that clash with yours.", "تمت إضافة {0} اختصار، وتخطي {1} لتعارضها."),
        ["import.bad"] = ("That file isn't a shortcut backup.", "هذا الملف ليس نسخة احتياطية."),
        ["updates"] = ("Updates", "التحديثات"),
        ["using"] = ("You are using version {0}.", "أنت تستخدم الإصدار {0}."),
        ["check"] = ("Check for updates", "البحث عن تحديثات"),
        ["checking"] = ("Checking…", "جارٍ البحث…"),
        ["latest"] = ("You have the latest version.", "لديك أحدث إصدار."),
        ["available"] = ("Version {0} is available.", "الإصدار {0} متوفر."),
        ["install"] = ("Download and install", "تنزيل وتثبيت"),
        ["downloading"] = ("Downloading version {0}…", "جارٍ تنزيل الإصدار {0}…"),
        ["restarting"] = ("Restarting…", "جارٍ إعادة التشغيل…"),
        ["update.failed"] = ("Update failed: {0}", "فشل التحديث: {0}"),
        ["page"] = ("Open GitHub page", "فتح صفحة GitHub"),
        ["privacy"] = ("Only the last few characters you type are held in memory, to spot a shortcut. They are never saved or sent anywhere.", "تُحفظ آخر أحرف تكتبها في الذاكرة فقط لاكتشاف الاختصار، ولا تُخزَّن أو تُرسل."),
        ["on"] = ("ON", "تشغيل"),
        ["off"] = ("OFF", "إيقاف"),
        ["tray"] = ("Closing the window keeps your shortcuts working. Click this icon to open it again.", "إغلاق النافذة لا يوقف الاختصارات. اضغط الأيقونة لفتحها."),
    };

    public static string T(string key) => Texts.TryGetValue(key, out var t) ? (Arabic ? t.Ar : t.En) : key;

    public static void Use(string language)
    {
        Current = language == "ar" ? "ar" : "en";
        foreach (var key in Texts.Keys) Application.Current.Resources["s." + key] = T(key);
    }
}
