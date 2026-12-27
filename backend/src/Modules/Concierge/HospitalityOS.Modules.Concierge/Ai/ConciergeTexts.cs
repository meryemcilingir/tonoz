using System.Globalization;

namespace HospitalityOS.Modules.Concierge.Ai;

/// <summary>
/// The concierge's fixed sentences in the five guest languages (EN, TR, DE, RU, AR; DE/RU/AR drafted, not reviewed by
/// native speakers — Q22): what the server says itself, without a model — "I don't know" (A10), the emergency (A11),
/// limits (A5), outcomes after a confirmation (A3) — and the simulated provider's scripted replies. Placeholders
/// <c>{0}</c>, <c>{1}</c> are filled with invariant numbers and the property's values.
/// </summary>
internal static class ConciergeTexts
{
    public const string NotKnown = nameof(NotKnown);
    public const string Emergency = nameof(Emergency);
    public const string MessageLimit = nameof(MessageLimit);
    public const string ToolLimit = nameof(ToolLimit);
    public const string TokenLimit = nameof(TokenLimit);
    public const string Unavailable = nameof(Unavailable);
    public const string ConfirmBelow = nameof(ConfirmBelow);
    public const string Greeting = nameof(Greeting);
    public const string Thanks = nameof(Thanks);
    public const string FromHotelInfo = nameof(FromHotelInfo);
    public const string MenuIntro = nameof(MenuIntro);
    public const string MenuEmpty = nameof(MenuEmpty);
    public const string FolioBalance = nameof(FolioBalance);
    public const string FolioUnavailable = nameof(FolioUnavailable);
    public const string NotOnMenu = nameof(NotOnMenu);
    public const string OrderPlaced = nameof(OrderPlaced);
    public const string RequestSent = nameof(RequestSent);
    public const string PrivacySet = nameof(PrivacySet);
    public const string LateCheckOutSent = nameof(LateCheckOutSent);
    public const string HandoverSent = nameof(HandoverSent);
    public const string ActionFailed = nameof(ActionFailed);
    public const string OrderToReception = nameof(OrderToReception);
    public const string OrderDeclined = nameof(OrderDeclined);

    private static readonly Dictionary<string, Dictionary<string, string>> _texts = new(StringComparer.Ordinal)
    {
        [NotKnown] = Texts(
            "I'm sorry, I don't know that. I can pass your question to reception — tap below to send it.",
            "Üzgünüm, bunu bilmiyorum. Sorunuzu resepsiyona iletebilirim; göndermek için aşağıya dokunun.",
            "Das weiß ich leider nicht. Ich kann Ihre Frage an die Rezeption weitergeben – tippen Sie unten, um sie zu senden.",
            "К сожалению, я этого не знаю. Я могу передать ваш вопрос на ресепшен — нажмите ниже, чтобы отправить.",
            "عذرًا، لا أعرف ذلك. يمكنني تحويل سؤالك إلى الاستقبال — اضغط أدناه لإرساله."),
        [Emergency] = Texts(
            "If this is an emergency, call {0} now. Reception has been alerted and will contact you right away.",
            "Acil bir durumsa hemen {0} numarayı arayın. Resepsiyona haber verildi, sizinle hemen iletişime geçecek.",
            "Wenn es ein Notfall ist, rufen Sie sofort {0} an. Die Rezeption wurde alarmiert und meldet sich sofort bei Ihnen.",
            "Если это экстренная ситуация, немедленно звоните {0}. Ресепшен уже оповещён и сразу свяжется с вами.",
            "إذا كانت هذه حالة طارئة، اتصل بالرقم {0} الآن. تم تنبيه الاستقبال وسيتواصل معك فورًا."),
        [MessageLimit] = Texts(
            "You've reached today's chat limit. Please contact reception — they're happy to help.",
            "Bugünkü sohbet sınırına ulaştınız. Lütfen resepsiyonla iletişime geçin; size memnuniyetle yardımcı olurlar.",
            "Sie haben das heutige Chat-Limit erreicht. Bitte wenden Sie sich an die Rezeption – man hilft Ihnen gern.",
            "Вы достигли дневного лимита сообщений. Пожалуйста, обратитесь на ресепшен — там с радостью помогут.",
            "لقد وصلت إلى حد المحادثة لهذا اليوم. يُرجى التواصل مع الاستقبال، سيسعدهم مساعدتك."),
        [ToolLimit] = Texts(
            "I've done a lot for you in the last hour. For anything else right now, please contact reception.",
            "Son bir saatte sizin için epey işlem yaptım. Şu an başka bir şey için lütfen resepsiyonla iletişime geçin.",
            "Ich habe in der letzten Stunde schon viel für Sie erledigt. Für alles Weitere wenden Sie sich bitte jetzt an die Rezeption.",
            "За последний час я уже многое для вас сделал. По другим вопросам сейчас, пожалуйста, обратитесь на ресепшен.",
            "لقد أنجزت لك الكثير خلال الساعة الماضية. لأي شيء آخر الآن، يُرجى التواصل مع الاستقبال."),
        [TokenLimit] = Texts(
            "The concierge is resting for today. Please contact reception — they're happy to help.",
            "Konsiyerj bugünlük dinleniyor. Lütfen resepsiyonla iletişime geçin; size memnuniyetle yardımcı olurlar.",
            "Der Concierge macht für heute Pause. Bitte wenden Sie sich an die Rezeption – man hilft Ihnen gern.",
            "Консьерж сегодня отдыхает. Пожалуйста, обратитесь на ресепшен — там с радостью помогут.",
            "الكونسيرج في استراحة اليوم. يُرجى التواصل مع الاستقبال، سيسعدهم مساعدتك."),
        [Unavailable] = Texts(
            "Sorry, I can't answer right now. Please try again in a moment or contact reception.",
            "Üzgünüm, şu anda yanıt veremiyorum. Lütfen birazdan tekrar deneyin ya da resepsiyonla iletişime geçin.",
            "Entschuldigung, ich kann gerade nicht antworten. Bitte versuchen Sie es gleich noch einmal oder wenden Sie sich an die Rezeption.",
            "Извините, сейчас я не могу ответить. Попробуйте чуть позже или обратитесь на ресепшен.",
            "عذرًا، لا يمكنني الرد الآن. يُرجى المحاولة بعد قليل أو التواصل مع الاستقبال."),
        [ConfirmBelow] = Texts(
            "Please check the details below and tap Confirm. Nothing happens until you do.",
            "Lütfen aşağıdaki ayrıntıları kontrol edip Onayla'ya dokunun. Siz onaylayana kadar hiçbir işlem yapılmaz.",
            "Bitte prüfen Sie die Angaben unten und tippen Sie auf Bestätigen. Vorher passiert nichts.",
            "Пожалуйста, проверьте детали ниже и нажмите «Подтвердить». До этого ничего не произойдёт.",
            "يُرجى التحقق من التفاصيل أدناه ثم الضغط على تأكيد. لن يحدث شيء قبل ذلك."),
        [Greeting] = Texts(
            "Hello! I'm the hotel's digital concierge. Ask me about the hotel, order room service or send a request.",
            "Merhaba! Ben otelin dijital konsiyerjiyim. Bana otel hakkında soru sorabilir, oda servisi sipariş edebilir ya da istek gönderebilirsiniz.",
            "Hallo! Ich bin der digitale Concierge des Hotels. Fragen Sie mich zum Hotel, bestellen Sie Zimmerservice oder senden Sie einen Wunsch.",
            "Здравствуйте! Я цифровой консьерж отеля. Спросите меня об отеле, закажите обслуживание в номер или отправьте запрос.",
            "مرحبًا! أنا الكونسيرج الرقمي للفندق. اسألني عن الفندق أو اطلب خدمة الغرف أو أرسل طلبًا."),
        [Thanks] = Texts(
            "You're welcome! Anything else I can do for you?",
            "Rica ederim! Sizin için yapabileceğim başka bir şey var mı?",
            "Gern geschehen! Kann ich sonst noch etwas für Sie tun?",
            "Пожалуйста! Чем ещё могу помочь?",
            "على الرحب والسعة! هل هناك شيء آخر يمكنني فعله لك؟"),
        [FromHotelInfo] = Texts(
            "From the hotel's information — {0}: {1}",
            "Otel bilgilerinden — {0}: {1}",
            "Aus den Hotelinformationen – {0}: {1}",
            "Из информации отеля — {0}: {1}",
            "من معلومات الفندق — {0}: {1}"),
        [MenuIntro] = Texts(
            "Here is what I found on the room-service menu: {0}. Tell me what you'd like.",
            "Oda servisi menüsünde bulduklarım: {0}. Ne istediğinizi söyleyin.",
            "Das habe ich auf der Zimmerservice-Karte gefunden: {0}. Sagen Sie mir, was Sie möchten.",
            "Вот что я нашёл в меню обслуживания номеров: {0}. Скажите, что бы вы хотели.",
            "هذا ما وجدته في قائمة خدمة الغرف: {0}. أخبرني بما تريد."),
        [MenuEmpty] = Texts(
            "Room service has nothing to offer right now. Please contact reception.",
            "Oda servisinde şu anda sunulabilecek bir şey yok. Lütfen resepsiyonla iletişime geçin.",
            "Der Zimmerservice hat gerade nichts im Angebot. Bitte wenden Sie sich an die Rezeption.",
            "Сейчас в меню обслуживания номеров ничего нет. Пожалуйста, обратитесь на ресепшен.",
            "لا تتوفر خدمة الغرف حاليًا. يُرجى التواصل مع الاستقبال."),
        [FolioBalance] = Texts(
            "Your current balance is {0} {1}. You can see every line under My bill.",
            "Güncel bakiyeniz {0} {1}. Tüm kalemleri Hesabım bölümünde görebilirsiniz.",
            "Ihr aktueller Saldo beträgt {0} {1}. Alle Posten sehen Sie unter Meine Rechnung.",
            "Ваш текущий баланс: {0} {1}. Все позиции — в разделе «Мой счёт».",
            "رصيدك الحالي {0} {1}. يمكنك رؤية جميع البنود في قسم فاتورتي."),
        [FolioUnavailable] = Texts(
            "Your bill isn't ready yet. Please try again in a moment or ask reception.",
            "Hesabınız henüz hazır değil. Lütfen birazdan tekrar deneyin ya da resepsiyona sorun.",
            "Ihre Rechnung ist noch nicht bereit. Bitte versuchen Sie es gleich noch einmal oder fragen Sie an der Rezeption.",
            "Ваш счёт ещё не готов. Попробуйте чуть позже или спросите на ресепшене.",
            "فاتورتك ليست جاهزة بعد. يُرجى المحاولة بعد قليل أو سؤال الاستقبال."),
        [NotOnMenu] = Texts(
            "I couldn't find that on the room-service menu. Would you like to see what's available?",
            "Bunu oda servisi menüsünde bulamadım. Mevcut seçenekleri görmek ister misiniz?",
            "Das habe ich auf der Zimmerservice-Karte nicht gefunden. Möchten Sie sehen, was es gibt?",
            "Я не нашёл этого в меню обслуживания номеров. Показать, что есть?",
            "لم أجد ذلك في قائمة خدمة الغرف. هل تريد رؤية المتاح؟"),
        [OrderPlaced] = Texts(
            "Your order is placed: {0} {1}, charged to your room. The kitchen confirms it within {2} minutes.",
            "Siparişiniz verildi: {0} {1}, oda hesabınıza yansıtılacak. Mutfak {2} dakika içinde onaylar.",
            "Ihre Bestellung ist aufgegeben: {0} {1}, auf Ihr Zimmer gebucht. Die Küche bestätigt sie innerhalb von {2} Minuten.",
            "Ваш заказ оформлен: {0} {1}, будет добавлен к счёту номера. Кухня подтвердит его в течение {2} минут.",
            "تم تقديم طلبك: {0} {1}، يُضاف إلى حساب غرفتك. سيؤكده المطبخ خلال {2} دقيقة."),
        [RequestSent] = Texts(
            "Done — your request was sent to the team. You can follow it under Requests.",
            "Tamam — isteğiniz ekibe iletildi. İsteklerim bölümünden takip edebilirsiniz.",
            "Erledigt – Ihr Wunsch wurde an das Team geschickt. Sie können ihn unter Wünsche verfolgen.",
            "Готово — ваш запрос передан команде. Следить за ним можно в разделе «Запросы».",
            "تم — أُرسل طلبك إلى الفريق. يمكنك متابعته في قسم الطلبات."),
        [PrivacySet] = Texts(
            "Done — your room sign is updated.",
            "Tamam — oda tabelanız güncellendi.",
            "Erledigt – Ihr Zimmerschild ist aktualisiert.",
            "Готово — табличка на вашем номере обновлена.",
            "تم — تم تحديث لافتة غرفتك."),
        [LateCheckOutSent] = Texts(
            "Your late check-out request was sent to reception. They will let you know if it's possible.",
            "Geç çıkış isteğiniz resepsiyona iletildi. Mümkün olup olmadığını size bildirecekler.",
            "Ihre Anfrage für einen späten Check-out wurde an die Rezeption geschickt. Man sagt Ihnen Bescheid, ob es möglich ist.",
            "Ваш запрос на поздний выезд передан на ресепшен. Вам сообщат, возможно ли это.",
            "أُرسل طلب تسجيل الخروج المتأخر إلى الاستقبال. سيخبرونك إن كان ذلك ممكنًا."),
        [HandoverSent] = Texts(
            "Reception has your message and will get back to you shortly.",
            "Resepsiyon mesajınızı aldı ve kısa süre içinde size dönecek.",
            "Die Rezeption hat Ihre Nachricht und meldet sich in Kürze bei Ihnen.",
            "Ресепшен получил ваше сообщение и скоро свяжется с вами.",
            "استلم الاستقبال رسالتك وسيتواصل معك قريبًا."),
        [ActionFailed] = Texts(
            "Sorry, that didn't work. Please try again or contact reception.",
            "Üzgünüm, bu işlem gerçekleşmedi. Lütfen tekrar deneyin ya da resepsiyonla iletişime geçin.",
            "Das hat leider nicht geklappt. Bitte versuchen Sie es noch einmal oder wenden Sie sich an die Rezeption.",
            "К сожалению, не получилось. Попробуйте ещё раз или обратитесь на ресепшен.",
            "عذرًا، لم ينجح ذلك. يُرجى المحاولة مرة أخرى أو التواصل مع الاستقبال."),
        [OrderToReception] = Texts(
            "Your order is above today's chat limit, so reception will confirm it with you first. Nothing is charged until they do.",
            "Siparişiniz bugünkü sohbet sınırının üzerinde; bu yüzden önce resepsiyon sizinle teyit edecek. Onaylanana kadar ücret yansıtılmaz.",
            "Ihre Bestellung liegt über dem heutigen Chat-Limit, daher bestätigt die Rezeption sie zuerst mit Ihnen. Bis dahin wird nichts berechnet.",
            "Ваш заказ превышает сегодняшний лимит чата, поэтому ресепшен сначала подтвердит его с вами. До этого ничего не списывается.",
            "طلبك يتجاوز حد المحادثة لهذا اليوم، لذا سيؤكده الاستقبال معك أولًا. لن يُحتسب أي مبلغ قبل ذلك."),
        [OrderDeclined] = Texts(
            "Reception could not accept this order from the chat. Nothing was charged — please call reception.",
            "Resepsiyon bu siparişi sohbet üzerinden kabul edemedi. Hiçbir ücret yansıtılmadı; lütfen resepsiyonu arayın.",
            "Die Rezeption konnte diese Bestellung aus dem Chat nicht annehmen. Es wurde nichts berechnet – bitte rufen Sie die Rezeption an.",
            "Ресепшен не смог принять этот заказ из чата. Ничего не списано — пожалуйста, позвоните на ресепшен.",
            "لم يتمكن الاستقبال من قبول هذا الطلب عبر المحادثة. لم يُحتسب أي مبلغ — يُرجى الاتصال بالاستقبال."),
    };

    /// <summary>The text in <paramref name="language"/> (English when the language is not one of the five), formatted invariantly.</summary>
    public static string Get(string key, string language, params object[] arguments)
    {
        var texts = _texts[key];
        var text = texts.TryGetValue(language, out var localized) ? localized : texts["en"];
        return arguments.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, arguments);
    }

    private static Dictionary<string, string> Texts(string en, string tr, string de, string ru, string ar) =>
        new(StringComparer.Ordinal) { ["en"] = en, ["tr"] = tr, ["de"] = de, ["ru"] = ru, ["ar"] = ar };
}
