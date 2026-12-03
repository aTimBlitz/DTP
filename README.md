# DTP - Daten Transfer Programm

Ein in C# und Avalonia UI geschriebenes Automatisierungs-Tool zur schnellen und effizienten Generierung von Word- (.docx) und Excel-Dokumenten (.xlsx) aus ERP-Rohdaten. 

Das DTP nimmt strukturierte und unstrukturierte Listen (CSV, TXT, XLSX), bündelt zusammengehörige Bauteile und Seriennummern zu logischen Auftrags-Sets und fügt diese vollautomatisch in vordefinierte Vorlagen ein.

[![DTP Vorschau](https://img.youtube.com/vi/lCIHfyXBnWg/maxresdefault.jpg)](https://youtu.be/lCIHfyXBnWg)

## Features (Version 1.2)

- **End-Level Importer & Auto-Muster:** Drag & Drop oder Datei-Auswahl für `.csv`, `.txt` und `.xlsx` (funktioniert auch, wenn die Quelldatei noch in Excel geöffnet ist). Inklusive Fast-Import, Live-Parser mit 3-Zeilen-Vorschau, Sonderzeichen-Filter und speicherbarem Standard-Muster inkl. Spaltenanzahl-Prüfung.
- **3-Nummern-Verlinkung (`SN`, `_Nr2`, `_Nr3`):** Neben der Haupt-Seriennummer können bis zu zwei weitere verlinkte Zusatznummern mitimportiert werden, die beim Verteilen und Drag & Drop stets als Einheit zusammenbleiben.
- **Interaktive Set-Verteilung (Drag & Drop 2.0):** Flüssiges Verschieben und Umsortieren von Nummern-Kacheln zwischen Rest-Pool und Aufträgen mit schwebender Vorschau-Karte am Cursor, Live-Einfügelinie und automatischer Ersetzung von `FEHLT!`-Plätzen.
- **Flexibler Multi-File Export:** Einzelne Vorlagen lassen sich per Checkbox temporär für den Export aktivieren oder deaktivieren, ohne sie aus der Liste zu entfernen.
- **Globale Dokumente & Dynamische Zähler:** Erstellung von projektübergreifenden Master-Übersichten (1x pro Export-Lauf) inklusive automatischer Zähler wie `{{Gesamt_Auftraege}}` oder `{{Summe_Bauteilname}}`.
- **Unzerstörbarer Export (Sperrschutz):** Das Programm umgeht Dateisperren bei geöffneten Word-/Excel-Dateien über Temp-Ordner-Kopien und automatische Zähler-Benennungen (`_1`, `_2`).
- **Dokumenten-Merge:** Automatisches Zusammenführen (Combine) von Einzeldokumenten zu einer großen Master-Datei über die Word-COM-Schnittstelle.

## Tech Stack

- **Framework:** .NET / C#
- **UI:** Avalonia UI (XAML)
- **MVVM-Pattern:** CommunityToolkit.Mvvm
- **Office-Schnittstellen & Tabellen-Import:** MiniWord & MiniExcel

## Platzhalter-Handbuch (Syntax)

Das Programm ersetzt Platzhalter in Vorlagen (z. B. `{{Platzhalter}}` oder `{{ Platzhalter }}` – Leerzeichen innerhalb der Klammern sind beliebig erlaubt) automatisch. Leerzeichen, Bindestriche und Punkte in Bauteilnamen werden intern zu Unterstrichen (z. B. `Kabel Mat` -> `Kabel_Mat`).

### 1. Normale Dokumente (Ein Bericht pro Auftrag)
- **Erstes Teil im Auftrag:**
  - `{{Produkt}}` -> Die erste Seriennummer des Produkts im aktuellen Auftrag.
  - `{{Produkt_Nr2}}` / `{{Produkt_Nr3}}` -> Die verlinkte 2. bzw. 3. Nummer des ersten Teils.
- **Spezifische Positionen (z. B. für Listen & Tabellen):**
  - `{{Produkt_1}}`, `{{Produkt_2}}`, `{{Produkt_3}}` -> Seriennummer an Position 1, 2, 3.
  - `{{Produkt_Nr2_1}}`, `{{Produkt_Nr3_1}}` -> Verlinkte 2. bzw. 3. Nummer an Position 1 (analog `_2`, `_3`, ...).
- **Auftrags-Metadaten:**
  - `{{Auftrag}}`, `{{Nutzer}}`, `{{Datum}}` sowie alle selbst definierten Zusatzfelder.

### 2. Globale Dokumente (Eine Übersicht für ALLE Aufträge)
Setzt den Haken **„Globales Dokument“** bei der Vorlage in der Export-Ansicht voraus!
- **Zähler & Summen:** `{{Gesamt_Auftraege}}`, `{{Summe_Produktname}}`
- **Spezifische Auftrags-Metadaten:** `{{Auftrag_1_Datum}}`, `{{Auftrag_2_Nutzer}}`
- **Auftragsübergreifende Nummern:**
  - Format: `{Bauteilname}_{Position-im-Auftrag}_{Auftrags-Position}`
  - *Beispiel:* `{{Produkt_1_2}}` -> 1. Seriennummer des Teils `Produkt` aus dem 2. Auftrag.
  - *Zusatznummern:* `{{Produkt_Nr2_1_2}}` / `{{Produkt_Nr3_1_2}}` -> Verlinkte 2. bzw. 3. Nummer dazu.

## Workflow

1. **Rohdaten laden & parsen (Schritt 1):** CSV/TXT/XLSX per Drag & Drop oder Dialog laden, Spalten (Bezeichnung, Seriennummer, Nr2, Nr3) zuweisen oder das gespeicherte Import-Muster automatisch anwenden.
2. **Globale Daten & Set-Bildung (Schritt 2):** Auftragsanzahl, globale Metadaten sowie Stückzahlen pro Auftrag festlegen.
3. **Auftragsdaten & Verteilung (Schritt 3):** Auftrags-Metadaten pflegen und Seriennummern per Drag & Drop zwischen Rest-Pool und Aufträgen feinjustieren.
4. **Export (Schritt 4):** Word/Excel-Vorlagen auswählen, Platzhalter-Status (Grün / Orange / Grau) prüfen und Einzel- oder Master-Dokumente generieren.
