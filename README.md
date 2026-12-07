# MUML

A **MUML** egy C# / .NET és Avalonia UI alapú asztali UML modellező alkalmazás (a Modelio mintájára), amely több UML-diagramtípust, interaktív vászonkezelést, teljes parancsalapú visszavonás/újraismétlés (Undo/Redo) támogatást, modell-validációt és szkriptelhető elemzőeszközöket kínál. Natív `.NET` és Avalonia felépítésének köszönhetően **Windows és Linux rendszeren is fut**.

---

## Támogatott UML diagramok és funkciók

### Class Diagram (Osztálydiagram)
* Osztályok (`Class`), interfészek (`Interface`), enumerációk (`Enum`) és adattípusok (`DataType`) létrehozása és szerkesztése.
* Típusbiztos attribútumok és metódusok (paraméterekkel és visszatérési típusokkal), láthatóság (`+`, `-`, `#`, `~`) és `static` / `abstract` beállítások.
* Kapcsolatok (asszociáció, aggregáció, kompozíció, általánosítás, megvalósítás, dependencia) kezelése, beleértve az irányítottságot (`Navigability` / vissza-irány), szerepköröket és multiplicitást.

### Activity Diagram (Aktivitásdiagram)
* Akciók (`Action`), döntési pontok (`Decision`), események és **Fork/Join** sávok (`R` billentyűvel 90°-onként forgatható) elhelyezése.
* **Action Pins** (bemeneti és kimeneti pinek) kezelése az elem szerkesztőablakában.
* Partíciók (`Partition` / `HorizontalPartition`) sávkezeléssel: a sávokba helyezett csomópontok együtt mozognak a konténerrel, a partíción belüli nyilak és töréspontok pedig közvetlenül kijelölhetők és szerkeszthetők.

### Sequence Diagram (Szekvenciadiagram)
* Életvonalak (`Lifeline`), aktorok (`Actor`), végrehajtási sávok (`Execution Specification`) és üzenetek (`Message`, `AsyncMessage`, `ReturnMessage`, `CreateMessage`, `DestroyMessage`, `SelfMessage`).
* Osztálydiagramban definiált osztályok kiválasztása a `Lifeline`-okhoz, valamint osztálymetódusok kötése az üzenetekhez; az `ExecutionSpec` sávokra is közvetlenül húzhatók üzenetek.
* Kombinált fragmentek (`CombinedFragment`) érvényes UML operátor-ellenőrzéssel (`alt`, `opt`, `loop`, `par`, `break`, `strict`, `seq`, `neg`, `critical`, `ignore`, `consider`, `assert`), `par` esetén alapértelmezett két szekcióval és szaggatott elválasztókkal, valamint dupla kattintással szerkeszthető `guard` feltétellel.
* `CreateMessage` nyíl célzása közvetlenül a cél-lifeline fejléc-dobozára, valamint `DestroyMessage` (`X`) után az életvonal megállítása és átméretezési korlátozása.

### State Machine Diagram (Állapotgép-diagram)
* Állapotok (`State`), összetett állapotok (`CompositeState`), kezdeti/végállapotok és pszeudoállapotok kezelése.
* Beágyazott állapotok és összetett állapotokon belüli átmenetek (`Transition`) kijelölése és szerkeszthetése.
* `entry /`, `do /` és `exit /` események és akciók támogatása.

---

## Szerkesztés, nézetek és elemzőeszközök

* **Interaktív vászon:** Nagyítás és kicsinyítés (`Ctrl + egérgörgő`), rácsra illesztés (`Snap`), okos igazítóvonalak, kézi töréspontok (`Ctrl + dupla kattintás` a nyílon) és **PNG export**.
* **Undo / Redo és projektkezelés:** Teljes parancsalapú előzmény (`Ctrl + Z` / `Ctrl + Y`), workspace-alapú projektlista, mentés (`Ctrl + S`) és nem mentett módosítások figyelmeztetése.
* **Modell-ellenőrzés és lekérdezés:**
  * **Consistency Audit:** A modell konzisztenciájának ellenőrzése és az érintett elemekre való ugrás.
  * **Visual Query:** Elem- és kapcsolatszűrés típus, név (akár regex) vagy kapcsolat alapján.
  * **Python Console:** Beépített szkriptfelület a modell bejárásához és automatizált műveletekhez.

---

## Hasznos billentyűparancsok

| Billentyű / Kombináció | Művelet |
| :--- | :--- |
| `Ctrl + S` | Projekt mentése |
| `Ctrl + Z` / `Ctrl + Y` | Visszavonás (Undo) / Újraismétlés (Redo) |
| `Ctrl + C` / `Ctrl + V` | Kijelölt elemek másolása / beillesztése |
| `F2` | Kijelölt elem vagy diagram átnevezése |
| `Enter` / `Dupla kattintás` | Elem- vagy kapcsolat-szerkesztő / választó megnyitása |
| `R` | Kijelölt **Fork/Join** elem forgatása 90°-onként |
| `Delete` / `Shift + Delete` | Eltávolítás a diagramról (maszkolás) / Törlés a modellből |
| `Ctrl + egérgörgő` | Nagyítás / kicsinyítés |
| `Esc` | Aktív rajzoló-/kapcsolateszköz visszavonása (Select mód) |

---

## Projekt felépítése

* `src/` — Az alkalmazás rétegei:
  * `ModelioClone.Core` — Modell- és diagramelemek, parancsok (`CommandManager`), projekt-szerializálás és workspace-kezelés.
  * `ModelioClone.Modules.Uml` — UML moduldefiníciók, paletták és alapértelmezett stílusok.
  * `ModelioClone.Services` — Automatikus elrendezés (`Layout`), konzisztencia-ellenőrzés (`Audit`), vizuális lekérdezés (`Query`) és Python szkriptelés (`Scripting`).
  * `ModelioClone.Desktop` — Avalonia UI asztali alkalmazás, interaktív `DiagramCanvas`, minimap, modellfa és dialógusablakok.
* `tests/ModelioClone.Tests` — Automatikus egységtesztek.
* `ModelioClone.slnx` — Megoldásfájl.

---

## Fejlesztés, futtatás és Linux támogatás

### Visual Studio-ban (Windows)
1. Nyisd meg a `ModelioClone.slnx` fájlt.
2. Állítsd be a `ModelioClone.Desktop` projektet indítandó projektként.
3. Fordítsd le (`Ctrl + Shift + B`) és indítsd el (`F5`).

### Parancssorból (.NET SDK)
```bash
dotnet build ModelioClone.slnx
dotnet test ModelioClone.slnx
dotnet run --project src/ModelioClone.Desktop/ModelioClone.Desktop.csproj
