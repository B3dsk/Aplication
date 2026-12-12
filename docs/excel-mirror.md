# Automatická záložná evidencia Excel – VCK-METROLOGY CENTER

Databáza ostáva jediným autoritatívnym zdrojom. Importovaný originál sa nemení. Samostatný výstup CCK-MC_Evidencia.xlsx obsahuje aktuálny stav meradiel, dostupnú históriu kalibrácií, príjmy a výdaje a čas vytvorenia. Obsahuje aj odvodené kalibračné termíny, nie len pôvodné Excelové hodnoty. Nie je to úplná databázová záloha.

## Pripravený prototyp
Príkaz na vyžiadanie nového výstupu:
    dotnet run --project "src/VCK-METROLOGY CENTER.Import" -- excel-mirror "C:\data\CCK-MC.db" "C:\data\offline-evidencia"

Výstup používa konzistentný čítací snapshot SQLite; najprv vytvorí a znovu otvorí dočasný XLSX, až potom nahradí posledný výstup. Pri ďalšom úspešnom nahradení ponechá predchádzajúcu verziu. Ak Excel drží súbor zamknutý a výmena zlyhá, príkaz oznámi chybu, databázu nemení. Používať iba vyhradený adresár na lokálnom disku servera, nie vstupný súbor ani synchronizovaný cloud. Formát výstupu nie je totožný s importnou šablónou.

## Integrácia do budúcej serverovej aplikácie (zatiaľ neimplementovaná)
Po úspešnom commite zmeny meradla, kalibrácie, presunu alebo príjmu/výdaja transakčne vytvoriť trvalú požiadavku na obnovu Excelu (outbox). Samostatný pracovník obnoví výstup, zlúči požiadavky, zaznamená poslednú úspešnú synchronizáciu a opakuje pri zamknutom súbore či výpadku. Používateľ nesmie dostať falošné hlásenie o úspešnom exporte. Pri štarte dobehnúť nezpracované požiadavky. V rozhraní zobraziť stav, čas posledného exportu a akciu obnoviť teraz. Oprava databázy sa robí riadenou obnovou alebo validovaným importom, nikdy automatickou spätnou synchronizáciou ručných úprav Excelu.

## Oprávnenia a výpadok
Úplný súbor musí byť prístupný iba oprávnenej dielni/IT prostredníctvom ACL; oddelenia nikdy nesmú čítať tento súbor. Oddelenia dostanú výhradne filtrovaný export cez server po kontrole aktuálneho priradenia. Offline kópie môžu ostať dostupné aj po presune meradla: trvalé oddelenové kópie sa preto automaticky nevytvárajú. Výstup neobsahuje binárne PDF certifikáty, účty ani kompletný audit. Samostatné zálohy databázy a certifikátov, šifrovanie, retencia P-26 a test obnovy zostávajú povinné. R-26 a R-27 ešte nie sú splnené. Nastavenie ACL, integračné testy, kompilácia a testovanie zamknutého súboru nie sú zatiaľ overené.
