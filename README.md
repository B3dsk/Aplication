# VCK Metrology Center (CCK-MC)

Vývojový prototyp metrologickej evidencie. Verzia 0.1.0 DEV. Prvý modul: lokálny náhľad a import XLSX do novej SQLite databázy, zdrojový kód v src/CCK-MC.Import. Návod: [Import](docs/import.md).

Plánovaná cieľová architektúra: ASP.NET Core, centrálna databáza, HTTPS, serverové oprávnenia. Nie je zatiaľ nasadená. Pred použitím je nutná zdokumentovaná validácia a bezpečnostné schválenie. Neznáma retenčná politika.

Do repozitára nepatria reálne údaje, Excel, certifikáty, zálohy ani prihlasovacie údaje. Všetky testy používajú výhradne generované syntetické dáta. 
