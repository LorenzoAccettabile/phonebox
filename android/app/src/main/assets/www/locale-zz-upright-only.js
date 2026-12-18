'use strict';
// PhoneBox interface translations for adding a widget to the upright layout only when landscape has no room (#1939).
// Loads after locale-zz-night.js and uses its deep merge.
window.PhoneBoxLocaleData = Object.assign(pbNightMerge(window.PhoneBoxLocaleData || {}, {
  "en": { "strings": { "s.js.addedUprightOnly": "Added to upright only: there is no room for it in landscape" } },
  "tr": { "strings": { "s.js.addedUprightOnly": "Yalnızca dikeye eklendi: yatayda yer yok" } },
  "de": { "strings": { "s.js.addedUprightOnly": "Nur hochkant hinzugefügt: im Querformat ist kein Platz" } },
  "fr": { "strings": { "s.js.addedUprightOnly": "Ajouté en portrait seulement : pas de place en paysage" } },
  "es": { "strings": { "s.js.addedUprightOnly": "Añadido solo en vertical: no hay sitio en horizontal" } },
  "it": { "strings": { "s.js.addedUprightOnly": "Aggiunto solo in verticale: in orizzontale non c’è spazio" } },
  "pt": { "strings": { "s.js.addedUprightOnly": "Adicionado só na vertical: não há espaço na horizontal" } },
  "pt-BR": { "strings": { "s.js.addedUprightOnly": "Adicionado só na vertical: não há espaço na horizontal" } },
  "ro": { "strings": { "s.js.addedUprightOnly": "Adăugat doar pe verticală: pe orizontală nu este loc" } },
  "nl": { "strings": { "s.js.addedUprightOnly": "Alleen staand toegevoegd: liggend is er geen ruimte" } },
  "pl": { "strings": { "s.js.addedUprightOnly": "Dodano tylko w pionie: w poziomie nie ma miejsca" } },
  "ru": { "strings": { "s.js.addedUprightOnly": "Добавлено только для вертикального экрана: на горизонтальном нет места" } },
  "el": { "strings": { "s.js.addedUprightOnly": "Προστέθηκε μόνο όρθια: στην οριζόντια δεν υπάρχει χώρος" } },
  "vi": { "strings": { "s.js.addedUprightOnly": "Chỉ thêm vào màn hình dọc: màn hình ngang không còn chỗ" } },
  "zh": { "strings": { "s.js.addedUprightOnly": "仅添加到竖屏：横屏没有空间" } },
  "ja": { "strings": { "s.js.addedUprightOnly": "縦向きにのみ追加しました：横向きには空きがありません" } },
  "ko": { "strings": { "s.js.addedUprightOnly": "세로 화면에만 추가했습니다: 가로 화면에는 공간이 없습니다" } },
  "id": { "strings": { "s.js.addedUprightOnly": "Ditambahkan ke tegak saja: tidak ada ruang di mendatar" } },
  "th": { "strings": { "s.js.addedUprightOnly": "เพิ่มในแนวตั้งเท่านั้น: แนวนอนไม่มีที่ว่าง" } },
  "uk": { "strings": { "s.js.addedUprightOnly": "Додано лише для вертикального екрана: на горизонтальному немає місця" } },
  "hi": { "strings": { "s.js.addedUprightOnly": "केवल खड़े लेआउट में जोड़ा गया: आड़े लेआउट में जगह नहीं है" } },
  "cs": { "strings": { "s.js.addedUprightOnly": "Přidáno jen na výšku: na šířku není místo" } },
  "ar": { "strings": { "s.js.addedUprightOnly": "أُضيف إلى الوضع العمودي فقط: لا مكان له في الوضع الأفقي" } },
  "zh-Hant": { "strings": { "s.js.addedUprightOnly": "僅加入直向畫面：橫向畫面沒有空間" } },
  "fa": { "strings": { "s.js.addedUprightOnly": "فقط به حالت عمودی اضافه شد: در حالت افقی جا نیست" } }
}));
