# VCK-METROLOGY CENTER
Vývojový projekt v0.6.6 DEV. Aktívny smer: natívna desktopová aplikácia Windows. Webový modul je pozastavený, zachovaný pre neskoršie rozšírenie. [Návod pre desktop](docs/desktop.md), [import](docs/import.md), [Excel mirror](docs/excel-mirror.md).

Žiadne reálne firemné údaje ani prihlasovacie údaje do repozitára. Projekt nie je validovaný na prevádzku. Spúšťač používa vývojový kanál desktop-dev; úspešné zostavenia main ho automaticky aktualizujú.

## Iba na vývoj a testovanie

[Stiahnuť vývojový spúšťač pre Windows x64](https://raw.githubusercontent.com/B3dsk/Aplication/main/Spustit_VCK-METROLOGY%20CENTER_DEV.cmd)

Stlačením Enter spustíte iba aplikáciu. Voľba **2** spustí aplikáciu spolu s lokálnym serverom pre mobilné testy, voľba **3** iba server. Server je súčasťou balíka `desktop-dev`, neinštaluje sa ako služba. Používa nešifrované HTTP. Používajte výhradne anonymizované údaje v dôveryhodnej súkromnej sieti.

## Android DEV

V [zozname vydaní](https://github.com/B3dsk/Aplication/releases?q=android-dev) stiahni `VCK-METROLOGY-CENTER-DEV.apk` pre Android 8 a novší. Zostavenie má vývojový podpis. Pri zmene podpisu treba predošlú DEV aplikáciu pred inštaláciou odinštalovať.

Bez servera vyber **Vyskúšať ukážkové údaje**. Pre spojenie s PC vyber v spúšťači voľbu 2 alebo 3, potvrď DEV a v mobile zadaj zobrazenú IPv4 adresu a štvormiestny PIN. Aplikácia umožňuje čítanie meradiel, histórie a PDF. Ukladá iba adresu servera. PIN ani token sa neukladajú na disk. Používaj iba anonymizované testovacie dáta na dôveryhodnej súkromnej sieti.
