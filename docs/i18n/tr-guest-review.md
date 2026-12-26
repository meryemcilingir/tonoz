# Turkish strings a guest reads — reviewed for v0.2.0

**Status: reviewed by the owner on 2026-12-26; the corrections are applied in `tr.json`** (status "İlgileniyoruz",
"Devam eden sipariş", check-in/out times with "en erken"/"en geç", the marketing and make-up-room texts, "Arızalı bir
şey var", the crustaceans allergen, the order confirmation, the room QR card line, and "ya da" instead of "veya" in
guest sentences — "veya" stays in the allergy notice). The table below is the reviewed text. Regenerate it after a
change to the guest app's `tr.json`; a new or changed guest string needs the owner's review again.

Scope: the whole guest app (`frontend/apps/guest/public/i18n/tr.json`, 148 strings) and the one staff-app
string printed on the room QR card. Staff strings are not part of this review. `{{ name }}` placeholders stay as they
are. Keys are grouped by the screen they belong to.

The install name of the guest app (`manifest.webmanifest`) is "Tonoz" in every language (owner).

## `common`

| Key | EN | TR |
|---|---|---|
| `common.loading` | Loading | Yükleniyor… |
| `common.retry` | Try again | Tekrar dene |

## `language`

| Key | EN | TR |
|---|---|---|
| `language.label` | Language | Dil |

## `offline`

| Key | EN | TR |
|---|---|---|
| `offline` | You are offline. Your stay details will update when you are back online. | Çevrimdışısınız. Bağlantı geri geldiğinde konaklama bilgileriniz güncellenecek. |

## `welcome`

| Key | EN | TR |
|---|---|---|
| `welcome.title` | Welcome | Hoş geldiniz |
| `welcome.body` | Scan the QR code in your room, or ask reception for your personal code. | Odanızdaki QR kodu okutun ya da resepsiyondan size özel bir kod isteyin. |

## `ended`

| Key | EN | TR |
|---|---|---|
| `ended.title` | Your guest access has ended | Misafir erişiminiz sona erdi |
| `ended.body` | Thank you for staying with us. If you are still our guest, please contact reception for a new code. | Bizi tercih ettiğiniz için teşekkür ederiz. Hâlâ otelimizde konaklıyorsanız yeni bir kod için lütfen resepsiyona başvurun. |

## `enter`

| Key | EN | TR |
|---|---|---|
| `enter.opening` | Opening your guest app… | Misafir uygulamanız açılıyor… |
| `enter.failedTitle` | Something went wrong | Bir sorun oluştu |
| `enter.failed` | We could not open your guest app. Please check your connection and scan the code again. | Misafir uygulamanızı açamadık. Lütfen bağlantınızı kontrol edip kodu yeniden okutun. |

## `room`

| Key | EN | TR |
|---|---|---|
| `room.title` | Welcome to your room | Odanıza hoş geldiniz |
| `room.intro` | To protect your privacy, please enter the last name the room was booked under. | Gizliliğinizi korumak için lütfen rezervasyonun yapıldığı soyadını girin. |
| `room.lastName` | Last name | Soyadı |
| `room.submit` | Continue | Devam |
| `room.required` | Please enter the last name. | Lütfen soyadınızı girin. |
| `room.mismatch` | This name does not match the guest of this room. Please check the spelling or contact reception. | Bu soyadı, odada konaklayan misafirle eşleşmiyor. Lütfen yazımı kontrol edin ya da resepsiyona başvurun. |
| `room.throttled` | Too many attempts for this room. Please wait {{ minutes }} minutes or contact reception. | Bu oda için çok fazla deneme yapıldı. Lütfen {{ minutes }} dakika sonra tekrar deneyin ya da resepsiyona başvurun. |
| `room.error` | We could not check the name right now. Please try again. | Soyadınızı şu anda doğrulayamadık. Lütfen tekrar deneyin. |
| `room.noStayTitle` | Please contact reception | Lütfen resepsiyona başvurun |
| `room.noStay` | There is no guest checked in to this room at the moment. Reception will be happy to help. | Şu anda bu odada konaklayan bir misafir görünmüyor. Resepsiyon ekibimiz size yardımcı olacaktır. |
| `room.unknownTitle` | Code not recognised | Kod tanınmadı |
| `room.unknown` | This room code is not recognised. Please scan the code in your room again or contact reception. | Bu oda kodu tanınmadı. Lütfen odanızdaki kodu yeniden okutun ya da resepsiyona başvurun. |

## `home`

| Key | EN | TR |
|---|---|---|
| `home.greeting` | Welcome to {{ hotel }} | Hoş geldiniz · {{ hotel }} |
| `home.stay` | Your stay | Konaklamanız |
| `home.room` | Room {{ number }} | Oda {{ number }} |
| `home.arrival` | Arrival | Giriş |
| `home.departure` | Departure | Çıkış |
| `home.checkOut` | Check-out is until {{ time }} on your day of departure. | Ayrılış gününüzde son çıkış saati: {{ time }} |
| `home.hotelInfo` | Hotel information | Otel bilgileri |
| `home.loadFailed` | We could not load your stay. Please try again. | Konaklama bilgilerinizi yükleyemedik. Lütfen tekrar deneyin. |
| `home.privacy` | Privacy | Gizlilik |
| `home.requests` | Requests | Talepler |
| `home.openRequests` | Open: {{ count }} | Açık talepler: {{ count }} |
| `home.roomService` | Room service | Oda servisi |
| `home.openOrders` | {{ count }} order(s) on the way | Devam eden sipariş: {{ count }} |
| `home.bill` | My bill | Hesabım |

## `hotel`

| Key | EN | TR |
|---|---|---|
| `hotel.title` | Hotel information | Otel bilgileri |
| `hotel.back` | Home | Ana sayfa |
| `hotel.checkIn` | Check-in from | Giriş saati (en erken) |
| `hotel.checkOut` | Check-out until | Çıkış saati (en geç) |
| `hotel.localTime` | Local time at the hotel | Oteldeki yerel saat |

## `privacy`

| Key | EN | TR |
|---|---|---|
| `privacy.title` | Privacy | Gizlilik |
| `privacy.intro` | Choose what we may do with your data. Nothing is switched on until you say so, and you can change it at any time. | Verilerinizle neler yapabileceğimizi seçin. Siz söyleyene kadar hiçbiri açık değildir; istediğiniz zaman değiştirebilirsiniz. |
| `privacy.saved` | Saved. | Kaydedildi. |
| `privacy.unavailable` | Your choices cannot be shown yet. Please try again in a moment or ask reception. | Seçimleriniz henüz gösterilemiyor. Biraz sonra tekrar deneyin ya da resepsiyona sorun. |
| `privacy.types.Marketing.title` | Offers and news | Kampanyalar ve haberler |
| `privacy.types.Marketing.text` | We may send you offers and news from the hotel. | Size otelimizle ilgili kampanya ve haberler gönderebiliriz. |
| `privacy.types.ProfileStorage.title` | Remember me | Beni hatırla |
| `privacy.types.ProfileStorage.text` | We keep your preferences for your next stay. | Tercihlerinizi bir sonraki konaklamanız için saklarız. |
| `privacy.types.AiProcessing.title` | Translation and AI assistance | Çeviri ve yapay zekâ desteği |
| `privacy.types.AiProcessing.text` | Your messages may be translated automatically and answered with the help of an AI service. | Mesajlarınız otomatik çevrilebilir ve bir yapay zekâ hizmetinin yardımıyla yanıtlanabilir. |

## `roomPrivacy`

| Key | EN | TR |
|---|---|---|
| `roomPrivacy.title` | Your room | Odanız |
| `roomPrivacy.failed` | We could not save this. Please try again. | Bu ayarı kaydedemedik. Lütfen tekrar deneyin. |
| `roomPrivacy.states.None.title` | No preference | Tercih yok |
| `roomPrivacy.states.None.text` | Housekeeping cleans your room as usual. | Odanız her zamanki gibi temizlenir. |
| `roomPrivacy.states.DoNotDisturb.title` | Do not disturb | Rahatsız etmeyin |
| `roomPrivacy.states.DoNotDisturb.text` | Nobody will come in. The day’s cleaning waits until you switch this off. | Odanıza kimse girmez. Günlük temizlik, bu ayarı kapatana kadar bekler. |
| `roomPrivacy.states.MakeUpRoom.title` | Please make up my room | Lütfen odamı temizleyin |
| `roomPrivacy.states.MakeUpRoom.text` | Housekeeping will come as soon as possible. | Kat görevlimiz en kısa sürede gelecektir. |

## `requests`

| Key | EN | TR |
|---|---|---|
| `requests.title` | Requests | Talepler |
| `requests.intro` | Ask for anything you need. You can follow each request here. | İhtiyacınız olan her şeyi isteyebilirsiniz. Her talebinizi buradan takip edebilirsiniz. |
| `requests.what` | What do you need? | Neye ihtiyacınız var? |
| `requests.categories.Towels` | Towels | Havlu |
| `requests.categories.Amenities` | Pillows, toiletries and other items | Yastık, banyo malzemesi ve diğer eşyalar |
| `requests.categories.Cleaning` | Cleaning | Temizlik |
| `requests.categories.MaintenanceIssue` | Something is broken | Arızalı bir şey var |
| `requests.categories.Other` | Something else | Başka bir konu |
| `requests.categories.EarlyCheckIn` | Early check-in | Erken giriş |
| `requests.describe` | Please describe it | Lütfen açıklayın |
| `requests.details` | Details (optional) | Ayrıntılar (isteğe bağlı) |
| `requests.languageHint` | Write in your own language. | Kendi dilinizde yazabilirsiniz. |
| `requests.send` | Send request | Talebi gönder |
| `requests.sent` | Thank you. Your request has been sent. | Teşekkür ederiz. Talebiniz gönderildi. |
| `requests.limited` | You have sent several requests in a short time. Please wait {{ minutes }} minutes or call reception. | Kısa sürede birkaç talep gönderdiniz. Lütfen {{ minutes }} dakika sonra tekrar deneyin ya da resepsiyonu arayın. |
| `requests.failed` | Your request could not be sent. Please try again. | Talebiniz gönderilemedi. Lütfen tekrar deneyin. |
| `requests.mine` | Your requests | Talepleriniz |
| `requests.none` | You have not sent any requests yet. | Henüz bir talep göndermediniz. |
| `requests.status.Received` | Received | Alındı |
| `requests.status.InProgress` | In progress | İlgileniyoruz |
| `requests.status.Completed` | Done | Tamamlandı |
| `requests.status.Cancelled` | Cancelled | İptal edildi |
| `requests.sentAt` | Sent at {{ time }} | Gönderilme saati: {{ time }} |
| `requests.loadFailed` | We could not load your requests. Please try again. | Taleplerinizi yükleyemedik. Lütfen tekrar deneyin. |

## `roomService`

| Key | EN | TR |
|---|---|---|
| `roomService.title` | Room service | Oda servisi |
| `roomService.allergyNotice` | Allergies or intolerances? Please tell our staff before ordering. | Alerjiniz veya intoleransınız mı var? Lütfen sipariş vermeden önce personelimize söyleyin. |
| `roomService.myAllergens` | Dishes with your recorded allergies are marked: {{ allergens }}. Unmarked dishes are not guaranteed to be free of them. | Kayıtlı alerjilerinizi içeren yemekler işaretlidir: {{ allergens }}. İşaretsiz yemeklerin bunları içermediği garanti edilmez. |
| `roomService.none` | Room service is not available right now. Please contact reception. | Oda servisi şu anda kullanılamıyor. Lütfen resepsiyonla iletişime geçin. |
| `roomService.contains` | Contains: {{ allergens }} | İçerir: {{ allergens }} |
| `roomService.yourAllergy` | Contains {{ allergens }}, which you told us you are allergic to. | Alerjiniz olduğunu belirttiğiniz bir madde içerir: {{ allergens }} |
| `roomService.inCart` | {{ count }} in your order | Siparişinizde: {{ count }} |
| `roomService.add` | Add | Ekle |
| `roomService.addNamed` | Add {{ name }} | Ekle: {{ name }} |
| `roomService.unavailable` | Not available right now | Şu anda mevcut değil |
| `roomService.cart` | Your order | Siparişiniz |
| `roomService.less` | One less {{ name }} | Bir azalt: {{ name }} |
| `roomService.more` | One more {{ name }} | Bir artır: {{ name }} |
| `roomService.total` | Total | Toplam |
| `roomService.chargedToRoom` | Charged to your room when it is delivered. | Teslim edildiğinde odanıza yansıtılır. |
| `roomService.notes` | Anything the kitchen should know? | Mutfağın bilmesi gereken bir şey var mı? |
| `roomService.confirmAllergy` | {{ items }} contain(s) something you are allergic to. Do you still want to order? | Alerjiniz olan bir madde içeren ürünler: {{ items }}. Yine de sipariş vermek istiyor musunuz? |
| `roomService.orderAnyway` | Order anyway | Yine de sipariş ver |
| `roomService.changeOrder` | Change my order | Siparişi değiştir |
| `roomService.order` | Order | Sipariş ver |
| `roomService.placed` | Thank you. The kitchen has your order. | Teşekkür ederiz. Siparişiniz mutfağa iletildi. |
| `roomService.nowUnavailable` | Sorry, no longer available: {{ items }}. We removed it from your order. | Üzgünüz, artık mevcut değil: {{ items }}. Siparişinizden çıkardık. |
| `roomService.failed` | Your order could not be sent. Please try again or call reception. | Siparişiniz gönderilemedi. Lütfen tekrar deneyin ya da resepsiyonu arayın. |
| `roomService.loadFailed` | The menu could not be loaded. | Menü yüklenemedi. |
| `roomService.mine` | Your orders | Siparişleriniz |
| `roomService.orderedAt` | Ordered at {{ time }} | Sipariş saati: {{ time }} |
| `roomService.cancel` | Cancel order | Siparişi iptal et |
| `roomService.status.Placed` | Sent to the kitchen | Mutfağa iletildi |
| `roomService.status.Accepted` | Accepted | Kabul edildi |
| `roomService.status.Preparing` | Being prepared | Hazırlanıyor |
| `roomService.status.Ready` | Ready | Hazır |
| `roomService.status.PickedUp` | On its way | Yolda |
| `roomService.status.Delivered` | Delivered | Teslim edildi |
| `roomService.status.Rejected` | Not accepted | Kabul edilmedi |
| `roomService.status.Cancelled` | Cancelled | İptal edildi |
| `roomService.ended.Kitchen` | The kitchen could not take this order. Nothing was charged. | Mutfak bu siparişi alamadı. Ücret alınmadı. |
| `roomService.ended.NotAccepted` | The kitchen could not confirm this order in time. Nothing was charged — please order again or call reception. | Mutfak bu siparişi zamanında onaylayamadı. Ücret alınmadı; lütfen yeniden sipariş verin ya da resepsiyonu arayın. |
| `roomService.ended.Guest` | You cancelled this order. | Bu siparişi iptal ettiniz. |
| `roomService.ended.Staff` | Our team cancelled this order. Nothing was charged. | Ekibimiz bu siparişi iptal etti. Ücret alınmadı. |
| `roomService.ended.GuestDeparted` | Cancelled at check-out. Nothing was charged. | Çıkışta iptal edildi. Ücret alınmadı. |

## `allergens`

| Key | EN | TR |
|---|---|---|
| `allergens.Gluten` | gluten | glüten |
| `allergens.Crustaceans` | crustaceans | kabuklular (karides, yengeç vb.) |
| `allergens.Eggs` | eggs | yumurta |
| `allergens.Fish` | fish | balık |
| `allergens.Peanuts` | peanuts | yer fıstığı |
| `allergens.Soybeans` | soy | soya |
| `allergens.Milk` | milk | süt |
| `allergens.Nuts` | nuts | sert kabuklu yemişler |
| `allergens.Celery` | celery | kereviz |
| `allergens.Mustard` | mustard | hardal |
| `allergens.Sesame` | sesame | susam |
| `allergens.Sulphites` | sulphites | sülfitler |
| `allergens.Lupin` | lupin | acı bakla |
| `allergens.Molluscs` | molluscs | yumuşakçalar |
| `allergens.Other` | other allergen | diğer alerjen |

## `bill`

| Key | EN | TR |
|---|---|---|
| `bill.title` | My bill | Hesabım |
| `bill.balance` | Current balance | Güncel bakiye |
| `bill.settleAtCheckOut` | You settle your bill at reception when you check out. | Hesabınızı çıkışta resepsiyonda kapatırsınız. |
| `bill.nothingYet` | Nothing on your bill yet. | Hesabınızda henüz bir kalem yok. |
| `bill.loadFailed` | Your bill could not be loaded. | Hesabınız yüklenemedi. |
| `bill.corrected` | corrected | düzeltildi |
| `bill.types.Charge` | Charge | Harcama |
| `bill.types.Payment` | Payment | Ödeme |
| `bill.types.Reversal` | Correction | Düzeltme |

## Printed for guests by the staff app

The room QR card (Settings → Rooms & QR cards) carries one fixed bilingual line.

| Key | EN | TR |
|---|---|---|
| `settings.rooms.cardText` | Scan to open your room's guest app · Misafir uygulamanızı açmak için okutun | Scan to open your room's guest app · Misafir uygulamanızı açmak için okutun |
