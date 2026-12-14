// Veyra's own translation layer — «ترجمة».
//
// Veyra translates by itself: it reads the picture it is showing with Windows'
// OCR, translates English into Arabic with the local model in ../../translate,
// and draws the Arabic back over the picture (dialogue at the bottom, menu and
// phone text where the words were). This panel only controls that local layer
// on 127.0.0.1:9232 — nothing is sent anywhere.
import QtQuick
import QtQuick.Controls
import QtQuick.Layouts

ColumnLayout {
    id: panel
    spacing: 12

    // The same panel is used by Veyra's settings and by the inspector's
    // «ترجمة» tab; compact drops the big title and the long introduction.
    property bool compact: false

    readonly property string baseUrl: "http://127.0.0.1:9232"
    readonly property url launchExecutable: Qt.resolvedUrl("../../translate/VeyraTranslate.exe")

    property bool up: false
    property bool starting: false
    property bool startFailed: false
    property bool show: true
    property bool menus: true
    property bool ocrReady: false
    property bool mtReady: false
    property string gameName: "GTA VI"
    property int beams: 4
    property string liveText: ""
    property string liveEn: ""
    property string note: ""
    property int items: 0
    property bool styleLoaded: false

    // Caption presentation, mirrored from the layer's /state document.
    property real capSize: 1.0
    property real capOpacity: 0.5
    property string capColor: "#FFFFFF"

    function getState(done) {
        const xhr = new XMLHttpRequest()
        xhr.onreadystatechange = function() {
            if (xhr.readyState !== XMLHttpRequest.DONE) return
            done(xhr.status === 200 ? xhr.responseText : "",
                 xhr.status ? qsTr("تعذر الاتصال بخدمة الترجمة (HTTP %1).").arg(xhr.status)
                             : qsTr("خدمة الترجمة لا تستجيب على 127.0.0.1:9232."))
        }
        xhr.open("GET", panel.baseUrl + "/state")
        xhr.timeout = 1500
        xhr.onerror = function() { done("", qsTr("تعذر الاتصال بخدمة الترجمة على هذا الجهاز.")) }
        xhr.ontimeout = function() { done("", qsTr("انتهت مهلة الاتصال بخدمة الترجمة.")) }
        try { xhr.send() } catch (e) { done("", String(e)) }
    }

    function post(body) {
        if (!panel.up) return
        const xhr = new XMLHttpRequest()
        xhr.open("POST", panel.baseUrl + "/cmd")
        xhr.setRequestHeader("Content-Type", "text/plain;charset=UTF-8")
        xhr.timeout = 2000
        xhr.onerror = function() { panel.note = qsTr("فشل إرسال الإعدادات إلى خدمة الترجمة.") }
        xhr.ontimeout = function() { panel.note = qsTr("انتهت مهلة إرسال الإعدادات إلى خدمة الترجمة.") }
        try { xhr.send(body) } catch (e) { panel.note = String(e) }
    }

    function refresh() {
        if (!panel.visible) return
        getState(function(text, error) {
            if (!text) {
                panel.up = false
                if (!panel.starting) panel.note = error
                return
            }
            try {
                const s = JSON.parse(text)
                panel.up = s.up === true
                panel.starting = false
                if (panel.up) panel.startFailed = false
                panel.show = s.show !== false
                panel.menus = s.menus !== false
                panel.ocrReady = s.ocr === true
                panel.mtReady = s.mt === true
                panel.gameName = s.game ? String(s.game) : panel.gameName
                panel.beams = Number(s.beams) || panel.beams
                panel.liveText = s.a || ""
                panel.liveEn = s.e || ""
                panel.items = Number(s.items) || 0
                panel.note = s.note ? String(s.note) : ""
                if (s.size !== undefined) panel.capSize = Number(s.size)
                if (s.opacity !== undefined && s.opacity !== null) panel.capOpacity = Number(s.opacity)
                if (s.color) panel.capColor = String(s.color)
                panel.styleLoaded = true
            } catch (e) {
                panel.up = false
                panel.note = qsTr("وصل رد غير مفهوم من خدمة الترجمة: %1").arg(String(e))
            }
        })
    }

    function launch() {
        if (panel.starting) return
        panel.starting = true
        panel.startFailed = false
        panel.note = ""
        startGuard.restart()
        // Launch the bundled helper directly; no separate script is needed.
        // The local state endpoint confirms whether the helper became ready.
        const filePath = String(panel.launchExecutable).replace(/^file:\/\/\//, "")
        if (typeof veyra !== "undefined" && typeof veyra.openPath === "function")
            veyra.openPath(decodeURIComponent(filePath))
        else
            Qt.openUrlExternally(panel.launchExecutable)
    }

    function applyStyle() {
        post(JSON.stringify({ size: panel.capSize, opacity: panel.capOpacity, color: panel.capColor }))
    }

    Timer {
        interval: 1200
        running: panel.visible
        repeat: true
        triggeredOnStart: true
        onTriggered: {
            panel.refresh()
            if (!panel.up && !panel.starting && !panel.startFailed)
                panel.launch()
        }
    }
    Timer {
        id: startGuard
        interval: 60000
        onTriggered: {
            panel.starting = false
            if (!panel.up) {
                panel.startFailed = true
                panel.note = qsTr("لم تستجب خدمة الترجمة خلال دقيقة. أعد المحاولة؛ ستظهر تفاصيل السبب هنا إذا بدأ المحرك.")
            }
        }
    }
    Timer { id: styleDebounce; interval: 220; onTriggered: panel.applyStyle() }

    readonly property string stateText: starting ? qsTr("جارٍ التشغيل…")
        : up ? (ocrReady && mtReady
                ? (show ? qsTr("يعمل · ترجمة فيورا") : qsTr("متصل · الترجمة مخفية"))
                : qsTr("متصل · المحركات لم تجهز"))
        : qsTr("غير متصل")

    VH1 { visible: !panel.compact; text: qsTr("ترجمة فيورا") }
    Text {
        Layout.fillWidth: true
        visible: !panel.compact
        text: qsTr("فيورا يترجم المصدر المفتوح داخل المشغل: يقرأ النص الظاهر ويعرض العربية كطبقة فوق الفيديو. لا يغيّر ملف المصدر أو يعيد ضغطه، لذلك لا تتأثر جودته. يبدأ المحرك المرفق تلقائياً، وكل المعالجة محلية بلا إنترنت.")
        color: Theme.t2
        font.family: Theme.fontUi
        font.pixelSize: Theme.fsBody
        wrapMode: Text.WordWrap
    }

    VGroup {
        VRow {
            label: qsTr("طبقة الترجمة")
            hint: starting ? qsTr("يُحمَّل محرك الترجمة والمحاكاة النصية، ثوانٍ قليلة…")
                : up ? qsTr("محلي فقط على 127.0.0.1 — لا يُرسل شيء للإنترنت")
                : startFailed ? qsTr("تعذر تشغيل الطبقة تلقائياً. اقرأ سبب المشكلة الظاهر أسفل اللوحة ثم أعد المحاولة.")
                : qsTr("تبدأ الطبقة تلقائياً عند فتح هذه الصفحة، وتبقى مع فيورا حتى توقفها")
            RowLayout {
                spacing: 6
                VTag {
                    text: panel.stateText
                    kind: panel.up ? (panel.show && panel.ocrReady && panel.mtReady ? "ok" : "acc")
                                   : (panel.starting ? "warn" : "")
                }
                VButton {
                    text: panel.starting ? qsTr("جارٍ التشغيل…") : qsTr("تشغيل")
                    visible: !panel.up
                    enabled: !panel.starting
                    onClicked: panel.launch()
                }
                VButton {
                    text: qsTr("إيقاف الطبقة")
                    visible: panel.up
                    ghost: true
                    onClicked: panel.post("quit")
                }
            }
        }

        VRow {
            label: qsTr("إظهار الترجمة")
            hint: qsTr("إخفاء الرسم فقط؛ الطبقة تبقى جاهزة وتعود فورًا")
            VSwitch {
                checked: panel.show
                enabled: panel.up
                opacity: enabled ? 1 : 0.4
                onToggled: checked => {
                    panel.show = checked
                    panel.post(JSON.stringify({ show: checked }))
                }
            }
        }

        VRow {
            label: qsTr("ترجمة القوائم والجوال")
            hint: qsTr("قوائم اللعبة وإعداداتها وشاشة الجوال — يُرسم العربي مكان الكلمات الإنجليزية")
            VSwitch {
                checked: panel.menus
                enabled: panel.up
                opacity: enabled ? 1 : 0.4
                onToggled: checked => {
                    panel.menus = checked
                    panel.post(JSON.stringify({ menus: checked }))
                }
            }
        }
    }

    VGroup {
        VRow {
            label: qsTr("لغة الترجمة")
            hint: qsTr("إنجليزي ← عربي. الترجمة تجري داخل الجهاز بمحرك فيورا، بلا إنترنت وبلا خدمة خارجية.")
            VTag { text: qsTr("العربية"); kind: "ok" }
        }
        VRow {
            label: qsTr("أسلوب الترجمة")
            hint: qsTr("«بالمعنى» يوازن عدة قراءات للجملة فيختار أقربها للمعنى (أبطأ قليلًا). «سريع» يأخذ أول قراءة حرفية.")
            VSeg {
                options: [
                    { id: "4", label: qsTr("بالمعنى") },
                    { id: "1", label: qsTr("سريع") }
                ]
                current: String(panel.beams)
                enabled: panel.up
                opacity: enabled ? 1 : 0.4
                onPicked: id => {
                    panel.beams = Number(id)
                    panel.post(JSON.stringify({ beams: panel.beams }))
                }
            }
        }
    }

    VGroup {
        VRow {
            label: qsTr("اللعبة")
            hint: qsTr("الترجمة تعمل مع أي لعبة؛ اختيار اللعبة يسمّيها في هذه اللوحة")
            VSeg {
                options: [
                    { id: "GTA VI", label: "GTA VI" },
                    { id: "GTA V", label: "GTA V" },
                    { id: "RDR2", label: "RDR2" },
                    { id: "other", label: qsTr("أخرى") }
                ]
                current: {
                    const g = panel.gameName
                    return (g === "GTA VI" || g === "GTA V" || g === "RDR2") ? g : "other"
                }
                enabled: panel.up
                opacity: enabled ? 1 : 0.4
                onPicked: id => {
                    panel.gameName = id === "other" ? qsTr("أي لعبة") : id
                    panel.post(JSON.stringify({ game: panel.gameName }))
                }
            }
        }
    }

    VGroup {
        VRow {
            label: qsTr("آخر سطر مترجم")
            hint: panel.up
                ? (panel.items > 0 ? qsTr("المعروض الآن: %1 سطرًا").arg(panel.items)
                                   : qsTr("بانتظار نص إنجليزي واضح في الصورة"))
                : qsTr("شغّل الطبقة أولًا")
            Column {
                width: 330
                spacing: 2
                Text {
                    width: parent.width
                    text: panel.liveText.length > 0 ? panel.liveText : "—"
                    color: panel.liveText.length > 0 ? Theme.t1 : Theme.t3
                    font.family: Theme.fontUi
                    font.pixelSize: Theme.fsBody
                    horizontalAlignment: Text.AlignRight
                    wrapMode: Text.Wrap
                    maximumLineCount: 2
                    elide: Text.ElideRight
                }
                Text {
                    width: parent.width
                    visible: panel.liveEn.length > 0
                    text: panel.liveEn
                    color: Theme.t3
                    font.family: Theme.fontUi
                    font.pixelSize: Theme.fsSmall
                    horizontalAlignment: Text.AlignRight
                    wrapMode: Text.Wrap
                    maximumLineCount: 1
                    elide: Text.ElideRight
                }
            }
        }
    }

    VGroup {
        VRow {
            label: qsTr("حجم الترجمة")
            hint: qsTr("نسبة إضافية فوق حجم الخط الأساسي")
            value: Math.round(panel.capSize * 100) + "%"
            VSlider {
                implicitWidth: 170
                from: 50; to: 200; value: panel.capSize * 100
                enabledControl: panel.up
                onMoved: {
                    panel.capSize = Math.round(value) / 100
                    panel.styleDebounce.restart()
                }
            }
        }
        VRow {
            label: qsTr("شفافية خلفية الترجمة")
            hint: qsTr("0% = بلا خلفية، 100% = خلفية معتمة")
            value: Math.round(panel.capOpacity * 100) + "%"
            VSlider {
                implicitWidth: 170
                from: 0; to: 100; value: panel.capOpacity * 100
                enabledControl: panel.up
                onMoved: {
                    panel.capOpacity = Math.round(value) / 100
                    panel.styleDebounce.restart()
                }
            }
        }
        VRow {
            label: qsTr("لون نص الترجمة")
            hint: qsTr("يُطبَّق فورًا على الطبقة فوق الصورة")
            VSeg {
                options: [
                    { id: "#FFFFFF", label: qsTr("أبيض") },
                    { id: "#FFE66D", label: qsTr("أصفر") },
                    { id: "#8FF7E8", label: qsTr("فيروزي") }
                ]
                current: panel.capColor
                enabled: panel.up
                opacity: enabled ? 1 : 0.4
                onPicked: id => {
                    panel.capColor = id
                    panel.styleDebounce.restart()
                }
            }
        }
    }

    Text {
        Layout.fillWidth: true
        visible: panel.note.length > 0
        text: panel.note
        color: Theme.warn
        font.family: Theme.fontUi
        font.pixelSize: Theme.fsSmall
        wrapMode: Text.WordWrap
    }

    Text {
        Layout.fillWidth: true
        text: qsTr("ملاحظة: الترجمة طبقة عرض منفصلة ولا تغيّر جودة المصدر. حين تكون اللعبة Fullscreen حصرياً لا تظهر الطبقة فوقها؛ اجعل العرض Windowed Borderless.")
        color: Theme.t3
        font.family: Theme.fontUi
        font.pixelSize: Theme.fsSmall
        wrapMode: Text.WordWrap
    }
}
