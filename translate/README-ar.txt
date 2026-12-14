Veyra — العربية / Arabic interface layer
========================================

What it does
------------
Veyra's compiled program carries an interface catalog with zh-CN, zh-TW, en
and ja only. Picking a language used to change that catalog and nothing else,
so «العربية» did not exist as a real choice, and the pages rewritten for the
translation tab looked frozen in Chinese.

The Arabic option is now its own layer:

  * Settings → «بدء التشغيل والنافذة» → لغة الواجهة → «العربية».
  * It is stored as the preference `uiArabic` (true/false) in
    runtime_local/user-data-2.0.0/qml-preferences.v1.json.
  * `qml/Veyra/Ar.qml` is a singleton: `Ar.t(source)` returns the Arabic
    wording while `uiArabic` is on, and `qsTr(source)` otherwise — so Chinese,
    English, 简体, 繁體 and 日本語 keep working exactly as before.
  * Every editable QML page calls `Ar.t(...)` instead of `qsTr(...)`; the
    switch is instant, no restart.

Regenerating the map
--------------------
The map is generated, not hand-kept:

    translate\python\python.exe translate\build_ar_ui.py

It scans every qml/Veyra/*.qml that still contains Chinese source strings,
translates them once (zh-CN → ar), caches the results in translate/ar-cache.json,
builds qml/Veyra/Ar.qml, and rewrites the remaining `qsTr("…")` calls to
`Ar.t("…")`. Re-running is fast: cached strings are not translated again.

Hand-pinned corrections live in OVERRIDES in that script (for example 补帧 is
«توليد الإطارات», not the machine's «حشو الإطار»). Add a key there and re-run.

What still shows another language
---------------------------------
Strings that live inside veyra_qml_ui.exe (C++, the menus it builds itself:
"Open a video or image", "Standby", "Custom…", the chain summary in the
inspector) are not QML and cannot be translated from outside. Everything the
QML pages draw is Arabic.

Quality preset
--------------
The «جودة عالية + إطارات عالية» card at the top of the quality tab is opt-in and
reversible: it saves the current values, switches SR to the top tier the backend
offers, FG to the device's maximum multiplier with strict pacing, motion
estimation to «الجودة», the edge shield on, and the output stabiliser to 80%
when an NR layer exists. Turning it off restores every saved value. A test hook
runs the same path headlessly: `veyra_qml_ui.exe --test-max`.

Video translation layer
-----------------------
Opening Settings → «ترجمة» or the inspector's translation tab starts
`translate/VeyraTranslate.exe` automatically; `start.vbs` no longer needs to be
run separately. If the model is missing, choose «تحميل النموذج وتشغيله» in the
panel. It downloads the 67 MB OPUS-MT English-to-Arabic CTranslate2 int8 model
once, verifies its SHA-256, stores it under the user's Local AppData, and starts
translation automatically. The source model is Helsinki-NLP/opus-mt-en-ar;
the conversion is published by Vorago Studios under Apache-2.0. The archive
includes the model card and license.

Translation is drawn as a separate on-screen overlay over the video currently
shown by Veyra. It does not write to, re-encode, or change the quality of the
source file. Internet is required for the first model download only; after that,
OCR and translation run locally. Neither video frames nor recognized text are
sent to a server. Keep the helper, Python runtime, and OCR script alongside the
main application.
