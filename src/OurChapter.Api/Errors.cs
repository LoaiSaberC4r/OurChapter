namespace OurChapter.Api;

public static class Errors
{
    public static IReadOnlyDictionary<string, (string English, string Arabic)> Catalog { get; } =
        new Dictionary<string, (string, string)>
    {
        ["language.invalid"] = ("Choose Arabic, English or mixed text", "اختر العربية أو الإنجليزية أو نصاً مختلطاً"),
        ["account.invalid"] = ("Account details could not be updated", "تعذر تحديث بيانات الحساب"),
        ["auth.denied"] = ("Check your credentials and verification code", "تحقق من بيانات الدخول ورمز التحقق"),
        ["book.locked"] = ("Reopen the book before editing", "أعد فتح الكتاب قبل التعديل"),
        ["book.state"] = ("Check the book state and pages", "تحقق من حالة الكتاب وصفحاته"),
        ["canvas.bounds"] = ("Check element size, position and rotation", "تحقق من حجم العنصر وموقعه ودورانه"),
        ["canvas.color"] = ("Enter a six-digit hexadecimal color", "أدخل لوناً سداسي الأرقام بالنظام الست عشري"),
        ["canvas.duplicate"] = ("Each element needs a unique ID", "يجب أن يكون لكل عنصر معرّف فريد"),
        ["canvas.large"] = ("The design exceeds the allowed size", "تجاوز التصميم الحجم المسموح"),
        ["capsule.locked"] = ("This capsule is locked", "هذه الكبسولة مغلقة"),
        ["catalog.definition"] = ("Provide a valid template or theme definition", "أدخل تعريفاً صالحاً للقالب أو النسق"),
        ["catalog.unavailable"] = ("Default categories are unavailable", "الفئات الافتراضية غير متاحة"),
        ["categories.invalid"] = ("Select at least one valid category without duplicates", "اختر فئة صالحة واحدة على الأقل دون تكرار"),
        ["categories.replacement"] = ("Select an alternative category for affected memories", "اختر فئة بديلة للذكريات المتأثرة"),
        ["category.custom"] = ("Only default categories can be reset", "يمكن إعادة ضبط الفئات الافتراضية فقط"),
        ["category.style"] = ("Check the category image, color and icon", "تحقق من صورة الفئة ولونها وأيقونتها"),
        ["chunk.incomplete"] = ("Upload the incomplete chunk again", "أعد رفع الجزء غير المكتمل"),
        ["chunk.size"] = ("The upload chunk has an invalid size", "حجم جزء الملف غير صالح"),
        ["date.future"] = ("Choose a future opening time", "اختر وقت فتح في المستقبل"),
        ["date.required"] = ("Select a valid date", "اختر تاريخاً صالحاً"),
        ["deletion.approval"] = ("The other partner must approve deletion", "يلزم موافقة الشريك الآخر على الحذف"),
        ["deletion.state"] = ("This deletion request is no longer eligible", "لم يعد طلب الحذف مؤهلاً"),
        ["dependency"] = ("Remove or replace references first", "أزل المراجع أو استبدلها أولاً"),
        ["email.invalid"] = ("Enter a valid email address", "أدخل بريداً إلكترونياً صالحاً"),
        ["history.conflict"] = ("Refresh the history before undoing this edit", "حدّث السجل قبل التراجع عن هذا التعديل"),
        ["invitation.closed"] = ("The invitation is already closed", "الدعوة مغلقة بالفعل"),
        ["invitation.invalid"] = ("This invitation is unavailable for this account", "الدعوة غير متاحة لهذا الحساب"),
        ["media.codec"] = ("The media could not be decoded", "تعذرت قراءة ترميز الوسائط"),
        ["media.duration"] = ("Recording length exceeds the limit or could not be verified", "مدة التسجيل تتجاوز الحد أو تعذر التحقق منها"),
        ["media.limit"] = ("This file exceeds the size limit for its type", "يتجاوز الملف حد الحجم المسموح لنوعه"),
        ["media.pixels"] = ("Image dimensions are outside the supported range", "أبعاد الصورة خارج النطاق المدعوم"),
        ["media.quarantined"] = ("File scanning did not approve this file", "لم يجتز الملف الفحص"),
        ["media.scope"] = ("This file cannot be used here", "لا يمكن استخدام الملف هنا"),
        ["media.signature"] = ("The file does not match its declared type", "محتوى الملف لا يطابق نوعه المحدد"),
        ["media.unavailable"] = ("One or more media files are unavailable", "ملف وسائط واحد أو أكثر غير متاح"),
        ["media.unsupported"] = ("Select a supported file type", "اختر نوع ملف مدعوماً"),
        ["operation.conflict"] = ("This operation identifier has already been used", "استُخدم معرّف العملية من قبل"),
        ["origin.invalid"] = ("The public site address is unavailable", "عنوان الموقع غير متاح"),
        ["parent.invalid"] = ("The original comment is unavailable", "التعليق الأصلي غير متاح"),
        ["partner.required"] = ("This action requires both partners", "يتطلب هذا الإجراء وجود الشريكين"),
        ["password.invalid"] = ("Check the password length", "تحقق من طول كلمة المرور"),
        ["photos.invalid"] = ("Choose between 1 and 100 distinct photos", "اختر من صورة واحدة إلى 100 صورة مختلفة"),
        ["primary.invalid"] = ("Choose the primary photo from the attached photos", "اختر الصورة الرئيسية من الصور المرفقة"),
        ["print.preview"] = ("Preview all pages at the new size and orientation before saving", "عاين جميع الصفحات بالحجم والاتجاه الجديدين قبل الحفظ"),
        ["print.resolution"] = ("Some images may print below 300 DPI", "قد تقل دقة طباعة بعض الصور عن 300 نقطة في البوصة"),
        ["push.disabled"] = ("Browser notifications are unavailable", "إشعارات المتصفح غير متاحة"),
        ["push.endpoint"] = ("Use an approved push service", "استخدم خدمة إشعارات معتمدة"),
        ["push.invalid"] = ("The browser subscription is invalid", "اشتراك المتصفح غير صالح"),
        ["qr.contrast"] = ("Use a darker QR color", "استخدم لوناً أغمق لرمز الاستجابة السريعة"),
        ["qr.invalid"] = ("Check the QR target and printed dimensions", "تحقق من وجهة الرمز وأبعاد الطباعة"),
        ["recipient.invalid"] = ("Select your partner as recipient", "اختر شريكك مستلماً"),
        ["recovery.expired"] = ("The recovery period has ended", "انتهت فترة الاستعادة"),
        ["sort.invalid"] = ("Choose a supported sort order", "اختر ترتيباً مدعوماً"),
        ["space.exists"] = ("This account already belongs to a space", "ينتمي الحساب بالفعل إلى مساحة"),
        ["space.full"] = ("This space cannot accept another member", "لا يمكن للمساحة قبول عضو آخر"),
        ["space.required"] = ("Join an available space to continue", "انضم إلى مساحة متاحة للمتابعة"),
        ["support.topic"] = ("Select a supported help topic", "اختر موضوع دعم متاحاً"),
        ["template.external"] = ("Templates cannot reference private media, memories or QR codes", "لا يمكن للقوالب الإشارة إلى وسائط أو ذكريات أو رموز استجابة سريعة خاصة"),
        ["upload.offset"] = ("Refresh the upload progress before resuming", "حدّث تقدم الرفع قبل المتابعة"),
    };
    public static string Message(string code, bool ar, string fallback) =>
        Catalog.TryGetValue(code, out var pair) ? ar ? pair.Arabic : pair.English : fallback;

    public static string Field(string name, bool ar) => name switch
    {
        "Email" => Message("email.invalid", ar, ""),
        "Password" => ar ? "استخدم كلمة مرور من 12 إلى 128 حرفاً" : "Use a password of 12 to 128 characters",
        "Language" => ar ? "اختر العربية أو الإنجليزية" : "Choose Arabic or English",
        "Content.Title" => ar ? "أدخل عنواناً من حرف إلى 200 حرف" : "Enter a title of 1 to 200 characters",
        _ => ar ? "تحقق من قيمة الحقل" : "Check this field"
    };
}
