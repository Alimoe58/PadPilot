# Feature-Vergleich: DualSenseX / DSX ↔ PadTuner

Stand: 28.10.2026. Grundlage sind nur die öffentlichen Feature-Beschreibungen
(dualsensex.com, GitHub-README von DualSenseX, Steam-Seite von DSX), nicht das Programm selbst.

Legende: ✅ vorhanden · 🗓️ im Fahrplan · ➕ Vorschlag für den Fahrplan · ❌ bewusst nicht geplant

## Controller und Verbindung

| Feature | DSX | PadTuner |
|---|---|---|
| DualSense über USB und Bluetooth | ✅ | ✅ |
| DualSense Edge | ✅ | ✅ erkannt, Zusatztasten (Fn, Rückseite) fehlen noch ➕ |
| DualShock 4 als echter Controller | ✅ (Steam) | ➕ |
| Akkustand | ✅ | ✅ (inkl. Ladestatus), Warnung bei niedrigem Akku (Benachrichtigung + Lightbar blinkt) |
| Tasten-/Stick-Tester | ✅ | ✅ inkl. Deadzones, Drift-Anzeige, Rundheitstest |
| Automatisch verbinden beim Start | ✅ | ✅ inkl. Hotplug |
| Option „Steam beenden“ beim Verbinden | ✅ | ✅ Hinweis im Tab Emulation, wenn Steam läuft, wie man Steam Input abschaltet |

## Emulation

| Feature | DSX | PadTuner |
|---|---|---|
| Xbox-360-Emulation (ViGEmBus) | ✅ | ✅ inkl. Deadzones und Rumble aus Spielen |
| DualShock-4-Emulation (inkl. Touchpad/Gyro) | ✅ | ✅ Tasten, Sticks, Trigger, Rumble, Touchpad und Bewegungssensoren (Gyro-Zielen) |
| Echten Controller verstecken (HidHide) | ✅ optional | ✅ automatisch während der Emulation, Installation per Knopf |
| Keine Emulation (nur Trigger/LEDs) | ✅ | ✅ |
| Virtueller DualSense | ✅ (DSX+, kostenpflichtig) | ❌ (kein offener Treiber dafür) |

## Ausgaben

| Feature | DSX | PadTuner |
|---|---|---|
| Lightbar-Farbe | ✅ | ✅ |
| Lichtszenen / Effekte (Atmen, Regenbogen, Akku-Farbe …) | ✅ (Steam) | ✅ Atmen, Regenbogen, Akkustand (atmet beim Laden) |
| Spieler-LEDs, Mikrofon-LED | ✅ | ✅ |
| Rumble | ✅ | ✅ |
| Adaptive Trigger mit Presets | ✅ | ✅ Widerstand, Abschnitt, Waffe, Vibration; fertige Vorlagen (Bogen, Pistole, Bremse …) |
| Weitere Trigger-Modi (DSX nennt 17 eigene Modi) | ✅ | ✅ 8 Modi: Widerstand, Abschnitt, Waffe, Vibration, Verlauf, Bogen, Galopp, Maschine |
| Audio über Lautsprecher/Kopfhörer am Controller (USB) | ✅ | ➕ später, Windows erkennt den DualSense per USB schon als Audiogerät |
| Audio-Haptik (Ton → Vibration, USB) | ✅ | ➕ später, aufwendig |
| Audio/Haptik über Bluetooth | ✅ (DSX+, kostenpflichtig) | ❌ (undokumentiert) |

## Eingabe-Zuordnung

| Feature | DSX | PadTuner |
|---|---|---|
| Touchpad als Maus | ✅ | ✅ Bewegen, Klicken (rechte Hälfte = Rechtsklick), Zwei-Finger-Scrollen, Antippen |
| Gyro als Maus | ✅ | ✅ mit Aktivierungstaste und Kalibrierung |
| Tasten neu belegen | ✅ | ✅ andere Taste, Aus, Taste/Kombination, Maus, Spezialaktion (pro Profil) |
| Controller → Tastatur/Maus (für Spiele ohne Controller-Support) | ✅ | ✅ Tasten → Tastatur/Maus, Sticks → Maus, WASD oder Pfeiltasten |
| Tastatur-Kürzel / Makros | ✅ (Shortcuts) | ✅ Tastenkombinationen (z. B. Strg+Umschalt+M); Makros ➕ |
| Kombinationen, Mehrfach-Tippen, Touchpad-Wischen, Turbo | – (nicht geprüft) | ✅ Taste oder Finger halten + Taste, 2×/3× tippen, Wischen in vier Richtungen, Turbo (pro Profil) |

## Spiele-Anbindung

| Feature | DSX | PadTuner |
|---|---|---|
| UDP-Server für Mods (Trigger, LEDs) | ✅ | ✅ eigenes JSON-Protokoll (docs/MOD-PROTOKOLL.md), Status-Antwort; DSX-Format nicht kompatibel |
| Textdatei-Methode für Mods | ✅ | ✅ |
| Spiele-Liste / Workshop-Profile | ✅ | ❌ (bräuchte einen eigenen Server) |

## Programm

| Feature | DSX | PadTuner |
|---|---|---|
| Profile speichern | ✅ | ✅ benannte Profile, Wechsel oben im Fenster und im Tray-Menü |
| Profil pro Spiel automatisch | – | ✅ Spiel (.exe) mit Profil verknüpfen, Wechsel beim Spielstart, zurück beim Beenden |
| Mikrofon stummschalten mit der Mic-Taste | ✅ | ✅ Windows-Mikrofon, Mic-LED zeigt den Zustand |
| Controller ausschalten (Bluetooth), automatisch bei Inaktivität | ✅ | ✅ |
| Mit Windows starten | ✅ | ✅ minimiert im Infobereich, ohne Admin-Rechte |
| In den Infobereich minimieren, minimiert starten | (nicht beschrieben) | ✅ |
| Mehrere Sprachen | ✅ 20+ | ✅ Deutsch, Englisch (weitere über .resx-Dateien) |
| Helles/dunkles Design, Hintergrundbilder, Rahmenfarbe | ✅ | ➕ |
| Selbst-Update | ✅ | ✅ Update-Hinweis über GitHub-Releases (Download per Klick, keine automatische Installation) |
| Firmware-Prüfung | ✅ (Steam) | ❌ |
| Statistiken, Erfolge, Steam Cloud | ✅ (Steam) | ❌ |

## Empfehlung für die Reihenfolge

1. **Schritt 3** um DS4-Emulation und HidHide erweitern. Beides gehört direkt zur Emulation.
2. **Schritt 4** (Touchpad/Gyro-Maus) zusammen mit Tasten-Neubelegung und Controller → Tastatur/Maus.
3. **Lichteffekte** und **weitere Trigger-Modi**, beides kleine Erweiterungen von Schritt 2.
4. **Schritt 5** (UDP) plus Textdatei-Methode.
5. **Schritt 6** (Profile, Autostart).
6. Danach optional: Audio über den Controller, Audio-Haptik, Design-Optionen, Selbst-Update.
