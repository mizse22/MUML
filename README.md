# MUML

A **MUML** egy C# / .NET és Avalonia UI alapú asztali UML modellező alkalmazás (a Modelio mintájára), több diagramtípussal, interaktív vászonkezeléssel, visszavonás/újraismétlés (Undo/Redo) rendszerrel és modell-ellenőrző eszközökkel.

## Főbb funkciók

### Támogatott UML diagramok
* **Class Diagram:** Osztályok, interfészek, enumerációk és adattípusok modellezése, típusbiztos attribútumokkal és metódusokkal, `static` beállításokkal, valamint asszociációk (köztük a vissza-irány / navigálhatóság) szerkesztésével.
* **Activity Diagram:** Akciók, döntési pontok, események és **Fork/Join** elemek (`R` billentyűvel 90°-onként forgatható), **Action Pins** kezelés, partíciók/sávok gyermekelem-mozgatással és sávon belüli nyilak/töréspontok szerkesztésével.
* **Sequence Diagram:** Életvonalak (`Lifeline`), végrehajtási sávok (`Execution Specification`) és üzenetek (`Message`, `AsyncMessage`, `CreateMessage`, `DestroyMessage`, `SelfMessage`), osztálydiagram-osztályok és metódusok használata, kombinált fragmentek operátor-ellenőrzéssel, `par` alapértelmezett szekciókkal és `guard` feltételekkel, `Create` nyíl közvetlen doboz-célzással, valamint `Destroy` (`X`) utáni életvonal-korlátozással.
* **State Machine Diagram:** Állapotok, összetett állapotok (`CompositeState`) beágyazással és sávon belüli átmenetek szerkesztésével, valamint `entry / do / exit` események támogatásával.

### Szerkesztés és munkafolyamat
* Interaktív vászon nagyítással (`Ctrl + görgő`), rácsra illesztéssel (`Snap`), okos igazítóvonalakkal, töréspont-szerkesztéssel és PNG exporttal.
* Teljes parancsalapú **Undo / Redo** előzmény (`Ctrl + Z` / `Ctrl + Y`) és projektmentés/betöltés.
* Beépített **Consistency Audit**, **Visual Query** és **Python Console** a modell lekérdezéséhez és automatizálásához.

## Projekt felépítése
* `src/` — Az alkalmazás rétegei (modell, parancsok, diagramok, UML modul, szolgáltatások és Avalonia asztali felület).
* `tests/ModelioClone.Tests` — Egységtesztek[cite: 12].
* `ModelioClone.slnx` — Megoldásfájl[cite: 12].

## Használat
1. Nyisd meg a `ModelioClone.slnx` megoldásfájlt Visual Studio-ban vagy `.NET` SDK-val[cite: 12].
2. Állítsd be az asztali projektet indítandóként, majd fordítsd és futtasd (`F5`).
3. Hozz létre új projektet a workspace-ben, vagy nyiss meg egy meglévőt.
