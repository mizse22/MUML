# MUML

A **MUML** egy C# / .NET 10 és Avalonia UI alapú asztali UML modellező alkalmazás (a Modelio mintájára), amely öt teljes körű UML-diagramtípust, interaktív vászonkezelést, parancsalapú visszavonás/újraismétlés (Undo/Redo) rendszert, modell-ellenőrzést és szkriptelhető elemzőeszközöket kínál. Natív `.NET` és Avalonia felépítésének köszönhetően **Windows és Linux rendszeren is fut**.

---

## Támogatott UML diagramok és funkciók

### 1. Use Case Diagram (Használatieset-diagram)
* **Elemek és rendszerszintű keretek:** Aktorok (`Actor`), használati esetek (`UseCase`) sztereotípia és absztrakt jelölés támogatásával, valamint rendszerhatár (`SystemBoundary`) konténer a rendszeren belüli funkciók elkülönítéséhez.
* **Használatieset-kapcsolatok:**
  * Asszociáció (`Association`) aktorok és használati esetek között, egyenes vonalvezetéssel.
  * «include» (`Include`) és «extend» (`Extend`) kapcsolatok használati esetek között automatikus sztereotípia-felirattal és szaggatott nyíllal.
  * Általánosítás (`Generalization`) aktorok között (pl. szerepkör-öröklődés) és használati esetek között.
* **Modell-validáció:** A vászon ellenőrzi a kapcsolatvégeket (pl. `Include`/`Extend` csak `UseCase` elemek között engedélyezett, `Aggregation`/`Composition` tiltott Use Case diagramban).

### 2. Class Diagram (Osztálydiagram)
* **Osztályozók és struktúrák:** Osztályok (`Class`), interfészek (`Interface`), enumerációk (`Enum`), adattípusok (`DataType`) és csomagok (`Package`) létrehozása, átméretezése és szerkesztése.
* **Típusbiztos attribútumok és metódusok:**
  * Attribútumok típusbiztos típusválasztással, láthatósági jelölésekkel (`+` public, `-` private, `#` protected, `~` package), alapértelmezett értékkel és `static` beállítással (aláhúzott megjelenítéssel).
  * Metódusok típusbiztos paraméterlistával, visszatérési típussal, láthatósággal, valamint `static` és `abstract` (dőlt betűs) beállításokkal.
  * Automatikus dobozmagasság-számítás a tagok száma alapján, és külön kapcsolható attribútum/operáció rekeszek.
* **Kapcsolatok, irányítottság és multiplicitás:**
  * Asszociáció (`Association`), irányított asszociáció, aggregáció (`Aggregation` — üres rombusz), kompozíció (`Composition` — teli rombusz), általánosítás (`Generalization`), megvalósítás (`Realization`) és dependencia (`Dependency`).
  * Az asszociációk navigálhatósága (`None`, `SourceToTarget`, `TargetToSource` — „vissza” irány, `Bidirectional`) külön állítható, mindkét végponton külön szerepkörrel (`Role`), láthatósággal és multiplicitással (`Multiplicity`, pl. `1`, `0..*`, `1..*`).
  * Párhuzamos kapcsolatok automatikus sávos eltolása két azonos elem között.

### 3. Activity Diagram (Aktivitásdiagram)
* **Vezérlési és eseménycsomópontok:** Kezdőpont (`ActivityInitial`), aktivitásvég (`ActivityFinal`), folyamvég (`FlowFinal`), akciók (`Action`), döntési/összefésülő csomópontok (`Decision`), jelküldés (`SendSignal`), eseményfogadás (`AcceptEvent`), időzítő esemény (`TimeEvent`) és adattároló (`DataStore`).
* **Forgatható Fork/Join:** Párhuzamos elágazás/szinkronizáció (`ForkJoin`), amely a kijelölés után az `R` billentyűvel 90°-onként forgatható vízszintes és függőleges elrendezés között.
* **Action Pins:** Az `Action` elemek szerkesztőablakában külön **Action Pins** fülön vehetők fel és törölhetők bemeneti (`inPin`) és kimeneti (`outPin`) adatpinek, amelyek az akció bal és jobb szélén kis négyzetekként és címkékkel jelennek meg.
* **Partíciók (Swimlanes):** Függőleges (`Partition`) és vízszintes (`HorizontalPartition`) sávok kezelése; a sávokba húzott csomópontok bekerülnek a partíció hierarchiájába, együtt mozognak a konténerrel, a partíción belüli `ControlFlow` és `ObjectFlow` nyilak (guard feltételekkel) és töréspontok pedig akadálymentesen kijelölhetők és szerkeszthetők.

### 4. Sequence Diagram (Szekvenciadiagram)
* **Életvonalak, aktorok és végrehajtási sávok:** `Lifeline`, `Actor` (szaggatott életvonallal) és `Execution Specification` (`ExecutionSpec`) elhelyezése, amely automatikusan az életvonal középvonalára igazodik és együtt mozog vele.
* **Üzenetek:** Szinkron üzenet (`Message`), aszinkron üzenet (`AsyncMessage`), válaszüzenet (`ReturnMessage`), példányosító üzenet (`CreateMessage`), megsemmisítő üzenet (`DestroyMessage`) és önmagára mutató üzenet (`SelfMessage`).
* **Osztálydiagram-integráció és ExecutionSpec kötés:**
  * A `Lifeline` elemre dupla kattintva kiválasztható a modell osztálydiagramjában definiált osztályok egyike.
  * Az üzenetekre dupla kattintva a definiált osztályok metódusai közül választható ki a meghívott művelet.
  * A szekvencia-üzenetek közvetlenül a keskeny `ExecutionSpec` sávokra kattintva is behúzhatók, és automatikusan a mögöttes életvonalhoz kapcsolódnak.
* **Kombinált fragmentek (`CombinedFragment`) és InteractionUse (`ref`):**
  * Érvényes UML operátorokra korlátozott/normalizált típuskezelés (`alt`, `opt`, `loop`, `par`, `break`, `strict`, `seq`, `neg`, `critical`, `ignore`, `consider`, `assert`).
  * A `par` fragment alapból két operandus-szekcióval (`[operand1]`, `[operand2]`) és szaggatott elválasztóvonallal jön létre.
  * Dupla kattintással megnyíló **Fragment Operator & Guard** ablakban állítható az operátor és a `guard` feltétel (`[feltétel]`).
* **`CreateMessage` és `DestroyMessage` (`X`) szabályok:**
  * A `CreateMessage` nyíl közvetlenül a cél-lifeline felső fejléc-dobozának oldalára mutat (nem a szaggatott életvonalra).
  * A `DestroyMessage` (`X`) pontjánál a szaggatott életvonal véget ér, és a `Lifeline` / `Actor` alsó széle nem méretezhető át az `X` alá.

### 5. State Machine Diagram (Állapotgép-diagram)
* **Állapotok és pszeudoállapotok:** Egyszerű állapotok (`State`), összetett állapotok (`CompositeState`), kezdeti állapot (`InitialState`), végállapot (`FinalState`), termináló (`Terminate`), sekély és mély előzmény (`ShallowHistory` — `H`, `DeepHistory` — `H*`), belépési és kilépési pontok (`EntryPoint`, `ExitPoint`), valamint döntési és `Fork/Join` csomópontok.
* **Beágyazott állapotok és átmenetek:** A `CompositeState` belsejébe húzott állapotok és pszeudoállapotok megmaradnak a konténerben és együtt mozognak vele; az összetett állapoton belüli átmenetek (`Transition`) is kijelölhetők és szerkeszthetők.
* **Állapot-viselkedések és átmenet-címkék:**
  * Állapotokon belül támogatott az `entry /`, `do /` és `exit /` események és műveletek megadása.
  * Átmeneteken (`Transition`) megadható kiváltó esemény (`ReceivedEvent`), őrfeltétel (`[Guard]`) és végrehajtott akció / küldött szignál (`/ action` vagy `/ ^signal`).

---

## Közös szerkesztési, nézet- és elemzőfunkciók

* **Interaktív vászon és útvonaltervezés:**
  * Nagyítás/kicsinyítés (`Ctrl + egérgörgő`), mozgatás (jobb/középső egérgomb vagy `Alt + bal gomb`), téglalapos kijelölés (marquee), rácsra illesztés (`Snap`) és okos igazítóvonalak (Smart Guides).
  * Kapcsolatok végpontjainak áthúzása másik elemre vagy az elem szélén való eltolása, alakító fogantyúk és kézi töréspontok (`Ctrl + dupla kattintás` a nyílon).
  * **PNG export** nagy felbontásban (`2x` skálázással).
* **Modellfa, diagramfülek és projektkezelés:**
  * Hierarchikus modellböngésző (Model Tree) diagramonkénti és elemhierarchia szerinti bontással, klónozással, testvérelem-létrehozással és maszkolással/unmaszkolással.
  * Több nyitott diagram fülönkénti váltása, átnevezése és törlése, valamint élő **Minimap / Outline** nézet.
  * Teljes parancsalapú **Undo / Redo** előzmény (`Ctrl + Z` / `Ctrl + Y`), workspace-alapú projektkezelés és nem mentett változásokra figyelmeztető mentési dialógus.
  * Jegyzetek (`Note`) és megkötések (`Constraint`) elhelyezése bármely diagramon.
* **Modell-ellenőrzés és szkriptelés:**
  * **Consistency Audit:** A modell konzisztenciájának ellenőrzése és az érintett elemre való azonnali ugrás.
  * **Visual Query:** Elem- és kapcsolatszűrés típus, név (akár reguláris kifejezéssel) vagy kapcsolattípus alapján.
  * **Python Console:** Beépített szkriptfelület a modell programozott bejárásához és módosításához.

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

## Letöltés (Windows), futtatás és Linux támogatás

**[⬇️ MUML.exe letöltése](https://github.com/mizse22/MUML/releases/latest/download/MUML.exe)** (Windows 64 bit, kb. 122 MB)

1. Töltsd le a `MUML.exe` fájlt.
2. Indítsd el dupla kattintással, telepíteni nem kell.
3. Mivel az alkalmazás nincs digitálisan aláírva, a Windows SmartScreen figyelmeztethet. Ilyenkor kattints a **További információ → Futtatás mindenképpen** gombra.

### Visual Studio-ban (Windows)
1. Nyisd meg a `ModelioClone.slnx` fájlt.
2. Állítsd be a `ModelioClone.Desktop` projektet indítandó projektként.
3. Fordítsd le (`Ctrl + Shift + B`) és indítsd el (`F5`).

### Linuxon (parancssorból)

Telepítsd a Gitet és a [.NET 10 SDK-t](https://learn.microsoft.com/dotnet/core/install/linux), majd nyiss egy terminált.

**1. A projekt letöltése**
```bash
git clone https://github.com/mizse22/MUML.git
cd MUML
```

**2. Az alkalmazás indítása**
```bash
dotnet run --project src/ModelioClone.Desktop/ModelioClone.Desktop.csproj
```

Az első indítás tovább tarthat, mert a program ekkor tölti le a függőségeket és fordul le. Később elég a `MUML` mappában a 2. lépés parancsát futtatni.

**Fejlesztőknek: fordítás és tesztek**
```bash
dotnet build ModelioClone.slnx
dotnet test ModelioClone.slnx
```
