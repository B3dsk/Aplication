> Historická dokumentácia starších verzií. Pre nové zostavenia použite [Central_Accounts](sharepoint-accounts.md).

# Prepojenie účtov VCK Desktop (DEV)

Oba počítače musia používať zostavenie s podporou párovania. Používajte iba skúšobné účty a jedinečné testovacie heslá. Pred pripojením zmeňte predvolené heslo lokálneho administrátora cez **Môj účet**.

1. Na oboch počítačoch sa prihláste ako miestny administrátor. V časti **Databáza → Priradiť spoločný priečinok OneDrive** zvoľte rovnaký zdieľaný priečinok. Lokálne cesty môžu byť rôzne.
2. Na počítači, kde už existujú požadované účty, otvorte **Používatelia → Vytvoriť zdroj**. Kód skopírujte cez Ctrl+A a Ctrl+C. Odovzdajte ho súkromne správcovi druhého počítača. Neukladajte ho do spoločného priečinka.
3. Po synchronizácii OneDrive zvoľte na druhom počítači **Používatelia → Pripojiť k zdroju**, vložte kód a overte počet účtov. Pri otvorenej stránke použite **Obnoviť účty**.
4. Odhláste sa, spustite aplikáciu znova a prihláste sa menom a heslom zo zdroja. Prístup k údajom oddelenia vyžaduje rovnaký názov oddelenia v evidencii.

## Správa a obmedzenia

Účty spravuje jeden zdrojový počítač. Po vytvorení účtu, zmene hesla, deaktivácii alebo odstránení sa zoznam uloží do priečinka Sync/Accounts-v1. Ak uloženie zlyhá, po obnovení spojenia použite **Odoslať účty**. Párovanie je viazané na pôvodný priečinok a profil Windows. Zmena priečinka evidencie existujúce párovanie nepresúva.

Administrátor zostáva lokálny a má prednosť pri zhode mena. Na pripojenom PC sa ostatné miestne účty dočasne skryjú. **Odpojiť** ich znova sprístupní. Odpojenie zdroja neodvolá už vydané kópie. Nový zdroj vyžaduje nové párovanie.

Každé prihlásenie overuje poslednú dostupnú podpísanú kópiu. OneDrive môže zmeny doručiť oneskorene. Kým nová kópia nedorazí, môže platiť aj staršie heslo alebo deaktivovaný účet. Otvorené relácie sa neukončia. Bez čitateľnej kópie funguje len lokálny admin.

Účty a audit ostávajú v lokálnej databáze accounts.db. Prenášajú sa údaje účtov okrem admina, náhodné soli a overovacie hodnoty PBKDF2-SHA256 so 600 000 iteráciami. Kópia je šifrovaná AES-GCM a podpísaná ECDSA. Kód umožňuje dešifrovať overovacie hodnoty. Chráňte ho ako heslo. Lokálne kľúče chráni Windows DPAPI. Ide o vývojové riešenie bez centrálnej správy relácií.
