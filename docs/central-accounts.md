# Spoločné testovacie účty VCK cez OneDrive

Používajte výhradne skúšobné účty a jedinečné testovacie heslá. Vytvorte osobitný zdieľaný priečinok pre účty, v ktorom môžu zapisovať iba dôveryhodní správcovia. Ostatným dajte iba čítanie. Kto môže zmeniť súbor, môže zmeniť aj oprávnenia. Súbor obsahuje mená, roly, oddelenia, históriu a overovacie hodnoty PBKDF2 so soľou. Nie je šifrovaný. Testovacie heslá nepoužívajte v iných službách.

1. Na všetkých PC použite rovnakú novú verziu VCK. Pred migráciou si odložte lokálne accounts.db. Ak už máte dve evidencie, použite ako miestny správca **Používatelia → Porovnať lokálne účty pred migráciou**. Na jednom PC exportujte zoznam, na druhom ho porovnajte. Export neobsahuje heslá ani ich overovacie hodnoty. Obsahuje osobné údaje, chráňte ho.
2. Len na jednom PC s požadovanými lokálnymi účtami použite **Používatelia → Vytvoriť spoločné účty**. Vyberte samostatný priečinok OneDrive. Overte lokálne heslo a nastavte nové heslo spoločného správcu. Prenesú sa lokálne účty vrátane neaktívnych. Starý párovaný zoznam na prijímajúcom PC sa nekopíruje. VCK sa zavrie.
3. Počkajte, kým sa VCK-Accounts.vckusers zobrazí na ostatných PC. Na každom ďalšom PC ako miestny správca vyberte **Používatelia → Pripojiť spoločné účty** a ten istý priečinok. Overte ľubovoľný aktívny spoločný účet. Po reštarte sa každý prihlasuje vlastným menom a heslom VCK.
4. Na ostatných PC môže spoločný správca zvoliť **Pridať chýbajúce lokálne účty**. Nové účty sa pridajú ako neaktívne. Overte oddelenie a rolu pred aktiváciou. Zhodné mená a miestny správca sa preskočia. Pri zhodách rozhoduje pôvodne vybraná evidencia.
5. Úpravy vrátane zmien hesiel robte na jednom PC naraz s právom zápisu. Pred ďalšou úpravou počkajte na OneDrive a použite **Obnoviť účty**. Po zmene roly sa prihláste znova.

## Obmedzenia

Aktívna je jedna logická evidencia. SQLite pre spoločné účty beží iba v pamäti. Každé prihlásenie číta miestnu kópiu spoločného súboru dostupnú cez OneDrive. Kým nepríde nová verzia, môže fungovať staré heslo aj deaktivovaný účet. Aplikácia odmietne zistenú zmenu počas úpravy, iné ID evidencie a viac súborov .vckusers. OneDrive neposkytuje distribuovaný zámok. Nevie zaručiť zachovanie súbežných zmien. Pri konflikte zastavte úpravy a porovnajte históriu verzií OneDrive pred obnovením jednej správnej kópie.

Miestne databázy sa neprepíšu. Pôvodný režim obnoví spoločný správca cez **Vrátiť lokálne účty**. Ak je spoločný súbor nedostupný, obnovte najprv synchronizáciu. Pri nutnej obnove pôvodného režimu so zatvorenou aplikáciou správca odloží iba súbor accounts.db.central z priečinka %LOCALAPPDATA%/VCK-MC/data. Zachovajte accounts.db aj pôvodné párovanie. Meradlá a certifikáty sa touto voľbou nemenia.
