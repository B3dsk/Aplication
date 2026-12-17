# VCK-METROLOGY CENTER
Vývojový projekt v0.1 DEV. Aktívny smer: natívna desktopová aplikácia Windows. Webový modul je pozastavený, zachovaný pre neskoršie rozšírenie. [Návod pre desktop](docs/desktop.md), [import](docs/import.md), [Excel mirror](docs/excel-mirror.md).

Žiadne reálne firemné údaje ani prihlasovacie údaje do repozitára. Projekt nie je validovaný na prevádzku. Spúšťač používa vývojový kanál desktop-dev; úspešné zostavenia main ho automaticky aktualizujú.

## Spoločné účty DEV

[Prvý štart so SharePointom](docs/sharepoint-accounts.md) • VCK vyhľadá synchronizovaný priečinok a načíta Central_Accounts.

### Voliteľná serverová verzia

[Server účtov](https://github.com/B3dsk/Aplication/releases/download/desktop-dev/VCK-MC-Accounts.zip) · [Nastavenie HTTPS a pripojenie počítačov](docs/central-accounts.md)

## Windows x64

[Stiahnuť DEV](https://github.com/B3dsk/Aplication/releases/download/desktop-dev/VCK-MC-DEV.zip) · [Stiahnuť DEMO](https://github.com/B3dsk/Aplication/releases/download/desktop-dev/VCK-MC-DEMO.zip)

Každý ZIP rozbaľte samostatne a otvorte `VCK-MC/VCK-MC.exe`. V DEMO použite admin / admin. Zmeny v deme sa po ukončení stratia.

## Iba na vývoj a testovanie

[Stiahnuť vývojový spúšťač pre Windows x64](https://raw.githubusercontent.com/B3dsk/Aplication/main/Spustit_VCK-METROLOGY%20CENTER_DEV.cmd)

Spúšťač otvorí priamo aplikáciu bez servera. Administrátor môže v Nastaveniach v časti Databáza cez Total Delete vybrať viac meradiel. Vymazanie platí pre aktívnu databázu. Audit zostane zachovaný a vymazané ID sa v tejto databáze nedajú opätovne použiť.

## Android DEV

V [zozname vydaní](https://github.com/B3dsk/Aplication/releases?q=android-dev) stiahni `VCK-METROLOGY-CENTER-DEV.apk` pre Android 8 a novší. Zostavenie má vývojový podpis. Pri zmene podpisu treba predošlú DEV aplikáciu pred inštaláciou odinštalovať.

Bez servera vyber **Vyskúšať ukážkové údaje**. Pre spojenie s PC použi samostatný spúšťač Spustit_VCK-METROLOGY CENTER_DEV_Server.cmd, potvrď DEV a v mobile zadaj zobrazenú IPv4 adresu a štvormiestny PIN. Aplikácia umožňuje čítanie meradiel, histórie a PDF. Ukladá iba adresu servera. PIN ani token sa neukladajú na disk. Používaj iba anonymizované testovacie dáta na dôveryhodnej súkromnej sieti.
