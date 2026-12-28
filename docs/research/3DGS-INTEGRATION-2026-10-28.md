# 3D Gaussian Splatting v GoPrevis: formáty a integrace celé pipeline

Datum ověření: **28. října 2026**. Stav: **výzkum uchován, integrace odložena, bez implementace**.

**Rozhodnutí Petra z 28. října 2026:** rozsah integrace je nyní příliš velký. Výzkum zachovat pro pozdější návrat; 3DGS zatím do GoPrevis nepřidávat. Níže uvedený návrh není aktivní realizační plán. K prototypu či integraci se vrátit až na nový výslovný pokyn.

Podklad: aktuální zdroj GoPrevis **0.20.0**, commit `11da2a59642788e41367354c6f8bf44320841af8`; primární specifikace, dokumentace a zdrojový kód níže. Doplněk GDGS nebyl v GoPrevis spuštěn a jeho výkon ani kvalita integrace zde nejsou změřené.

## 1. Doporučení

**Přidat přímý import Gaussian splatů jako plnohodnotného typu 3D assetu.** Největší přínos vidím v prostředích: skutečná naskenovaná lokace nebo vygenerovaný svět, do kterého vložíme naše editovatelné lidi, zvířata, vozidla, motion klipy a kamery.

Základem má být společný objekt **LocationAsset = splatový vzhled + pomocná geometrie + prostorová metadata**. Vzhled lokace se vykreslí ze splatů. Pomocná geometrie poskytne podlahu, stěny, opěrné plochy a překážky pro výběr, umístění objektů, kontrolu drah a spolehlivější depth pass. Postavy zůstanou na existujících rigovaných modelech a mocap pipeline.

Tato kombinace může zrychlit stavbu lokací a dát AI videu bohatší obrazovou referenci se skutečnou paralaxou. Zda zlepší výsledné generované video, je hypotéza k praktickému A/B testu, nikoliv výsledek tohoto výzkumu.

```mermaid
flowchart TD
    A[Fotografie / video lokace / generovaný svět] --> B[3DGS soubor: PLY, SPZ, SOG nebo GS-GLB]
    B --> C[Import: detekce, převod souřadnic, měřítko, cache]
    C --> D[LocationAsset v projektu]
    D --> E[Splatový renderer: vzhled prostředí]
    D --> F[Pomocná geometrie a pojmenované oblasti]
    F --> G[Umístění postav, drahy, kontrola překážek]
    H[Rigované postavy + mocap + korekční klíče] --> G
    G --> I[Společná časová osa a kamery]
    E --> I
    I --> J[RGB + depth + pose + exportní manifest]
    J --> K[Vividia / další nástroj pro AI video]
```

## 2. Co je 3DGS a co je skutečně uloženo v souboru

3D Gaussian Splatting představuje scénu množinou prostorových Gaussiánů. Každý má polohu, velikost a orientaci, průhlednost a informaci o barvě; spherical harmonics (SH) mohou popsat změnu vzhledu podle směru pohledu. Renderer je promítá a skládá do obrazu. Z fotografie či videa nejprve musíme scénu zrekonstruovat; samotné otevření fotografií nenahradí tento výpočet. [Původní práce a ukázky INRIA](https://repo-sam.inria.fr/fungraph/3d-gaussian-splatting/)

Výsledkem obvykle není souvislý polygonový povrch s materiály, kostrou a pojmenovanými objekty. Z toho plyne:

- kamera může měnit pozici a získat paralaxu;
- sken si nese zachycené osvětlení a část odlesků;
- splat sám neurčuje spolehlivě, kam položit nohu, kudy lze projít nebo kde je sedák;
- naskenovaný člověk nemá automaticky kostru pro naše BVH motion klipy;
- fotografie nepokrývající zadní stranu či vyšší pohled nevytváří jistotu, že z těchto míst bude sken dobře vypadat.

Celý samostatně zachycený objekt lze posouvat, otáčet a animovat jako celek. Kosterní deformace vyžaduje další reprezentaci nebo navázání splatů na mesh. Příkladem výzkumné cesty je **Gaussian Frosting**, kde Gaussiány drží na deformovatelném povrchu. To je další vývojová větev, nikoliv automatická vlastnost obyčejného PLY. [Frosting, ECCV 2024](https://anttwo.github.io/frosting/)

## 3. Formáty a pořadí podpory

„3DGS“ označuje reprezentaci, nikoliv jednu univerzální příponu. Import musí kontrolovat obsah, verzi a datový profil.

| Formát | Co znamená pro nás | Doporučená role |
|---|---|---|
| Gaussian PLY | Rozšířený PLY s Gaussiánovými atributy; běžný mesh/point-cloud PLY není totéž. Je objemný, ale vhodný pro kontrolu a výměnu dat. | První referenční importer a archivní master. |
| SPZ | Komprimovaný formát Niantic. Aktuální v4 používá Zstandard a oddělené proudy atributů; v1–3 jsou starší gzip varianta. | Priorita pro skutečný uživatelský import a přenos velkých skenů. Podporu deklarovat po verzích. |
| SOG | Kvantizovaná data zabalená do textur a metadat; bundlované `.sog` je archiv. | Praktický distribuční formát, zejména při využití GDGS / PlayCanvas workflow. |
| GLB/glTF + `KHR_gaussian_splatting` | Standardizovaný popis splatů v glTF scéně. Nestačí pouze umět běžný GLB mesh. | Perspektivní výměna celé scény, v první etapě nekomprimovaný profil podporovaný dekodérem. |
| `.splat`, `.compressed.ply`, `.ksplat` | Existující starší a specifické varianty s různou kompresí a obsahem SH. | Doplňkový import nebo převod; nevolit je jako jediný interní standard. |
| USDZ / NuRec | Balíčky mohou spojovat splaty a další prostorová data, ale varianty nejsou vzájemně totožné. | Pozdější interoperabilita pro konkrétní ověřený zdroj. |
| 4DGS / sekvence PLY | Časově proměnná data, několik různých reprezentací a nároků na přehrávání. | Samostatná další etapa. |

**Aktuální změna proti starším přehledům:** specifikace `KHR_gaussian_splatting` už při kontrole uvádí stav **Complete, Ratified**. Definuje potřebné atributy, barevný prostor a pravidla zobrazení. Současná podpora GLB v GoPrevis však tuto funkci sama nepřidává. [Specifikace Khronos](https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_gaussian_splatting/README.md)

SPZ knihovna dokumentuje v4 i načítání starších verzí a explicitní převody souřadných systémů. Uváděné přibližně desetinásobné zmenšení proti PLY je vlastnost komprese souboru, nikoliv příslib stejně malého využití GPU paměti. [SPZ](https://github.com/nianticlabs/spz)

SOG používá ztrátovou kvantizaci; samotné datové WebP textury mají zůstat bezztrátové. PlayCanvas uvádí typicky 15–20× menší soubory proti PLY, ale výsledek závisí na datech. [SOG specifikace](https://developer.playcanvas.com/user-manual/gaussian-splatting/formats/sog/)

### Importní pravidla

1. Rozpoznat běžný GLB mesh versus GLB s Gaussian extension; rozpoznat Gaussian PLY podle atributů.
2. Dekódovat do jednoho interního schématu: pozice, kovariance nebo scale/rotation, opacity, SH, barevný prostor a původní transformace.
3. Zachovat informaci o pořadí quaternionu, případném logaritmickém scale/logit opacity, stupni SH a anti-aliasing profilu. Různé formáty neukládají všechno ve stejném tvaru.
4. Explicitně převést osy a jednotky do souřadnic GoPrevis. Při změně souřadného základu správně zacházet i s orientací a SH, ne pouze přehodit XYZ.
5. Udržet vztah mezi splatem, jeho proxy meshem a importovanými kamerami. Automatické centrování nesmí každou část posunout jinam.
6. Původní soubor zachovat a od něj oddělit obnovitelnou cache pro konkrétní verzi rendereru. Opakovaná ztrátová konverze nemá přepisovat master.

Postshot do PLY přidává mimo jiné údaje o barevném prostoru, anti-aliasingu a world origin. Importer je musí zpracovat nebo srozumitelně oznámit nepodporovaný profil. [Postshot export](https://activation.jawset.com/docs/d/Postshot%2BUser%2BGuide/Interface/Radiance%2BField%2BExport)

## 4. Doporučené vstupní workflow

### A. Skutečná lokace

1. Nejdřív stanovit přibližnou kamerovou dráhu a důležité kontaktní plochy.
2. Pořídit ostré překrývající se snímky s posunem kamery, z více výšek a z obou stran důležitých překážek. Samotné otáčení na místě dává málo geometrické informace.
3. Zrekonstruovat a optimalizovat scénu. **Postshot** umí začít z fotografií/videa; **Brush** přijímá například data z COLMAP nebo Nerfstudio a má přenosný trénovací základ.
4. Vyčistit výsledek: oříznout okraje, odstranit floaters, zkontrolovat pohybující se lidi/auta a díry po odstraněném obsahu.
5. Zkalibrovat skutečné měřítko, podlahu a orientaci. Zachovat master PLY a připravit komprimovanou pracovní variantu.
6. Připravit pomocnou geometrii: mesh ze stejné rekonstrukce, odvozený kolizní mesh nebo ručně vytvořené jednoduché plochy.
7. Importovat do GoPrevis, přidat editovatelné postavy a auta, vytvořit pohyb a kamery a exportovat podklady.

[Postshot: vstup a příprava scény](https://www.jawset.com/docs/d/Postshot%2BUser%2BGuide/Getting%2BStarted), [Brush: podporované vstupy a platformy](https://github.com/ArthurBrussee/brush)

Pro mobilní záznam je relevantní také **Scaniverse / Niantic Spatial Capture**. Aktuální oficiální nabídka zahrnuje iOS/Android a export SPZ; dostupnost konkrétního exportu a tarifu je potřeba ověřit pro používaný účet. [Niantic Capture](https://www.nianticspatial.com/products/capture)

**SuperSplat** je vhodný externí editor pro vyčištění, výběr částí a přípravu assetu. **SplatTransform** umí převody mezi běžnými formáty a tvorbu voxelových/kolizních podkladů. Do první verze GoPrevis není nutné přidávat vlastní trénink ani celý splat editor. [SuperSplat cleanup](https://developer.playcanvas.com/user-manual/supersplat/editor/editing-splats/), [SplatTransform](https://github.com/playcanvas/splat-transform)

### B. Prostředí vytvořené AI

Stejná importní cesta může přijímat vygenerovaný svět. **Marble / World Labs** dokumentuje export Gaussian splatů i collider a kvalitnějších meshů. Pro GoPrevis je zajímavá právě dvojice vzhledového splatu a geometrie. Vygenerovaný svět ale není měření skutečné lokace; je třeba ověřit průchodnost, měřítko a prostorovou návaznost. Exporty a komerční práva mají vlastní podmínky tarifu. [Marble workflow](https://www.worldlabs.ai/blog/marble-world-model), [aktuální nabídka](https://marble.worldlabs.ai/pricing)

Jednosnímkové metody typu **SHARP** mohou vytvářet splaty pro blízké nové pohledy. Pro velký přelet nebo oblet budovy bych na ně nespoléhal: jediný obraz nepozoruje skryté části světa. Navíc aktuální licence vah SHARP omezuje použití na výzkum a vylučuje produktový vývoj/komerční produkt; není to vhodná výchozí přibalená funkce GoPrevis. [SHARP výsledky](https://apple.github.io/ml-sharp/), [licence vah](https://github.com/apple-aiml-research/ml-sharp/blob/main/LICENSE_MODEL)

### Příklad našeho přeletu přes silnici

Ulice a fasády mohou být splatovým prostředím. Dvojice před obchodem, projíždějící auta, chodci a psi zůstanou samostatnými rigovanými či běžnými objekty. Kameru budeme plánovat stejně jako nyní, ale u skutečné lokace. Pro vysokou část přeletu potřebujeme odpovídající pokrytí při snímání. Lidi a auta už zachycené ve statickém skenu nelze automaticky rozhýbat jako naše knihovní modely.

## 5. Možnosti rendereru v Godotu

Nejvhodnějším kandidátem pro první experiment je **ReconWorldLab GDGS**, aktuální vydání **3.3.0**. Dokumentace uvádí import Gaussian PLY, compressed PLY, legacy SPLAT, SOG v2, nekomprimovaného Gaussian GLB a konkrétního NuRec USDZ profilu. Přímé SPZ v tomto seznamu není; pro něj potřebujeme vlastní adaptér nebo převod při importu. Kód je pod MIT. [GDGS](https://github.com/ReconWorldLab/godot-gaussian-splatting), [licence](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/main/LICENSE)

| Cesta | Vhodnost pro GoPrevis | Co musíme ověřit |
|---|---|---|
| GDGS Raster | První volba pro prototyp: dokumentuje podporu našeho Compatibility rendereru. | Řazení pro každou kameru, deterministický export, depth a práce s více splaty. |
| GDGS Compute | Alternativa pro přesnější řazení v dlaždicích. | Vyžaduje Forward+, compositor, více GPU paměti a regresi současného zobrazení GoPrevis. |
| Vlastní renderer | Největší kontrola nad passy a synchronizací. | Výrazně větší rozsah. Zvažovat až podle výsledků konkrétních problémů adaptéru. |
| Externí renderer | Užitečný referenční obraz nebo záložní offline cesta. | Synchronizace kamer, barev, hloubky a kompozice s našimi animovanými meshi. |

GDGS Raster vykresluje pomocí MultiMesh a datových textur, používá asynchronní CPU řazení. Compute má odlišnou cestu přes CompositorEffect. Výkonnostní čísla z dokumentace doplňku jsou měření jeho autora, nikoliv našeho programu. [Porovnání backendů](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/main/docs/rendering-backends.md)

**Nedoporučuji nyní přepínat celou aplikaci na Forward+.** Nejdřív ověřit Raster na skutečném GoPrevis workflow. Pokud neprojde kvalitou nebo synchronizací, teprve porovnat Compute variantu. Dostupnost backendu sama nepotvrzuje funkční Windows/macOS/Linux balíček našeho programu.

## 6. Konkrétní nálezy při kontrole kódu

### 6.1 Více pohledů potřebuje více sad řazení

GoPrevis sdílí `World3D` mezi hlavním viewportem a náhledem a vytváří další viewport pro export. GDGS Raster naproti tomu v `_find_camera()` hledá kameru viewportu, do kterého uzel patří, a pro uzel drží jednu dokončenou sadu pořadí. Z toho vyplývá riziko: pracovní pohled může určovat řazení použité i v náhledu nebo exportu z jiné kamery.

To je závěr z architektury zdrojů, zatím ne reprodukovaná chyba v běžícím GoPrevis. Návrh řešení: sdílet těžká splatová data, ale držet **pořadí a vykreslovací stav podle konkrétního viewportu/kamery**. Pro více pohledů nestačí přepínat jednu globální kameru.

Zdroje: [GoPrevisApp.cs](../../scripts/GoPrevisApp.cs), [GoPrevisShotExport.cs](../../scripts/GoPrevisShotExport.cs), [GDGS raster backend](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/c22024b33a24e06d8629c654825fabd0485b2dba/addons/gdgs/runtime/render/raster/raster_render_backend.gd).

### 6.2 Export potřebuje potvrzení připraveného snímku

Současný `CaptureShotImage()` čeká dva procesní snímky a `FramePostDraw`. GDGS mezitím může stále používat poslední dokončené pořadí z workeru. Navrhuji explicitní `PrepareView(camera, time, size)` a potvrzení, že výsledek odpovídá aktuálním maticím, transformacím a času. Offline export může počkat; nesmí odevzdat jiný obraz jen proto, že se uživatel před exportem díval opačným směrem.

Po dokončení přípravy se tentýž stav použije pro color, depth a pose. Testovat i skoky v čase a export snímků v opačném pořadí. [Stávající export](../../scripts/GoPrevisShotExport.cs), [GDGS sort driver](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/main/addons/gdgs/runtime/render/raster/raster_sort_driver.gd)

### 6.3 Současný depth pass splaty správně nezpracuje

`ControlPassRenderer.BeginDepthPass()` přepisuje materiály objektů typu `MeshInstance3D`. GDGS Raster vytváří `MultiMeshInstance3D`; jeho shader má `depth_draw_never`. Prosté přidání doplňku tedy neposkytne odpovídající hloubku. Navíc nahrazení splatového shaderu obyčejným depth materiálem by ztratilo projekci a alfa tvar Gaussiánů.

Potřebujeme samostatný depth režim rendereru nebo explicitní proxy depth, včetně vypnutí barevných splatů při příslušném průchodu. Jinak by do „depth“ obrazu mohlo pronikat RGB prostředí a pose occlusion by vycházela z chybných hodnot. [ControlPassRenderer.cs](../../scripts/Export/ControlPassRenderer.cs), [GDGS shader](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/c22024b33a24e06d8629c654825fabd0485b2dba/addons/gdgs/runtime/render/raster/materials/gaussian_raster.gdshader)

### 6.4 Umístění, výběr a rozměry potřebují geometrii a vlastní bounds

Import běžného modelu dnes vytváří trimesh collision. `Place on object` a výběr používají raycasty, rámování a další funkce využívají bounds. Pro splaty je třeba přidat vlastní bounds z dat a explicitně označenou proxy geometrii. Samotné GPU čtyřúhelníky splatů nejsou vhodným podkladem pro tyto funkce. [Import modelu](../../scripts/GoPrevisApp.cs), [umístění objektů](../../scripts/GoPrevisPlacement.cs)

### 6.5 Aktuální pipeline už obsahuje exportní popis záběru

GoPrevis 0.20.0 zapisuje do manifestu `shot`: objekty, pohyby, dráhy, kamery a intervaly `inFrame`, využitelné navazujícím Directorem ve Vividii. Pro nové prostředí rozšířit tento kontrakt: typ assetu, popis lokace, kalibrace a pojmenované oblasti, režim depth a informace o případné proxy aproximaci.

`inFrame` je nyní test promítnutého bounding boxu. Není to důkaz viditelnosti jednotlivých povrchů za překážkami. U velkého splatu bude jeho AABB často v záběru skoro pořád; významovou informaci musí dodat menší pojmenované oblasti nebo samostatná analýza. [GoPrevisShotContent.cs](../../scripts/GoPrevisShotContent.cs)

## 7. Návrh integrace od souboru po předání videa

| Část pipeline | Navrhované doplnění |
|---|---|
| Import | Detektor formátu, dekodéry, kalibrace os/měřítka, progress a cancel. V exportované aplikaci volat runtime dekodér; editorový Godot import plugin nestačí. |
| Asset a cache | Zdrojový soubor, hash, formát/verze, data rendereru, bounds, proxy a metadata. Oddělit původní data a odvozenou cache. |
| Projekt | Nový typ objektu a verzované schéma. Save As zabalí potřebné zdroje a proxy do `.assets`, projekt ukládá relativní odkazy. |
| Undo/Redo | Ukládat transformace, parametry a reference; nekopírovat miliony splatů do každého stavu historie. |
| Knihovna a UI | Kategorie Locations v existujících Objects; jeden importní postup, miniatura a přehledné vlastnosti. Žádná nutná nová hlavní záložka. |
| Scéna | Výběr, rámování, umístění, gizmo, viditelnost a transformace celého assetu. |
| Animace | Běžné transformové klíče a dráha pro celý rigidní splatový objekt; lidé/zvířata dále používají stávající rigy a motion vrstvy. |
| Renderer | Správná kompozice s meshi, samostatný stav pro každý pohled, předvídatelná kvalita a práce s pamětí. |
| Kamery | Editor, náhled i export používají stejné projekční konvence, aspect, lens a stejné časové vzorkování. |
| Export | Color, zvolený depth, alfa/coverage podle potřeby, pose s korektním zakrytím a jednoznačný manifest. |
| AI Director | Dostane proxy, bounds, kotvy a popisy oblastí; ověřuje plán přes skutečné renderované pohledy. |
| Vividia / další AI video | Přijímá existující klipy a doplněný manifest. Miliony Gaussiánů není nutné posílat jazykovému modelu. |

Navržená anglická jména v UI: **Import 3D asset**, **Location**, **Set scale**, **Align ground**, **Proxy geometry**, **Preview quality**. Výchozí import pracuje s celou lokací; pokročilé údaje zůstanou sbalené ve vlastnostech.

Základní datový kontrakt může obsahovat `sourceFormat`, `sourceVersion`, `sourceHash`, `metersPerUnit`, `sourceToWorld`, `colorSpace`, `shDegree`, `bounds`, `proxyPath`, `regions`, `depthMode`. Jde o návrh, nikoliv hotové názvy tříd nebo existující API.

## 8. RGB, depth a pose: pravidla pro kvalitní podklady

### RGB

Splat se musí stát skutečnou součástí renderované scény. Současné camera BG je jiná funkce: editorová reference bez scene paralaxy a bez exportu. U splatů musí být společné světové transformace, kamera a kompozice s animovanými objekty.

### Depth

U průhledných překrývajících se Gaussiánů neexistuje vždy jedno zjevné „místo povrchu“. Například očekávaná hloubka je vážený průměr příspěvků a může ležet mezi přední větví a zadní stěnou. `gsplat` odlišuje akumulovanou a očekávanou hloubku; novější API také odlišuje camera depth a vzdálenost podél paprsku. [gsplat rasterization](https://docs.gsplat.studio/main/apis/rasterization.html)

Navrhuji dva jasně popsané režimy:

- **Geometry depth:** rigované modely + proxy prostředí. Vhodný první kontrolovatelný výstup; jemnost závisí na proxy.
- **Hybrid / splat depth:** pozdější kombinace splatové hloubky, coverage a známé geometrie. Potřebuje vlastní validaci hran, průhlednosti a konzistence s RGB.

V manifestu vždy uvést význam depth, jednotky, near/far, zacházení s neznámými pixely a použití proxy. Near/far držet stejné po celý záběr. Pro mezivýpočty preferovat float data; současné RGB8 depth PNG mohou zůstat kompatibilním výstupem, kvalitnější 16bit/float varianta je samostatné rozšíření.

### Pose

Stávající humanoidní a zvířecí rigy zůstávají zdrojem kloubů. Splat prostředí žádné klouby automaticky nedodá. Hloubka prostředí však musí vstoupit do viditelnosti pose passu: člověk za zdí nemá být nesprávně považovaný za nezakrytého. Skenované postavy, které zůstaly součástí prostředí, se nemají vydávat za editovatelné aktéry.

### Proxy není neviditelný RGB objekt „jen tak“

Je nutné řídit, ve kterém passu proxy existuje. Při běžném zobrazení nemá překrýt fotografický splat šedým meshem. V depth a fyzických dotazech ji naopak potřebujeme. Jen přidat běžný neprůhledný collider mesh do stejné vrstvy nestačí.

## 9. Geometrie, světla a AI plánování

Proxy lze vytvořit z původní fotogrammetrie, ručně nebo voxelizací splatů. PlayCanvas SplatTransform dokumentuje i `.collision.glb`; GDGS má vlastní editorovou cestu k podobné kolizní geometrii. Skenovanou podlahu, dveře a sedáky je přesto nutné zkontrolovat. Hrubé voxelové vyplnění může zavřít skutečný průchod. [Tvorba kolizních meshů](https://developer.playcanvas.com/user-manual/splat-transform/collision/)

Doporučuji začít podlahami, stěnami a kontaktními plochami důležitými pro konkrétní záběr. Jemné listí nemusí mít detailní kolizi, ale může být důležité pro zakrytí v RGB. Tyto dvě potřeby se nemají sloučit do jednoho nerozlišeného pojmu „mesh“.

GDGS 3.3 nabízí přisvětlování přes odvozený lighting proxy. Jeho dokumentace současně uvádí, že neodstraní původní zachycené světlo a že splaty přes proxy stíny vrhají, ale samy vržené stíny nepřijímají. Pro první verzi doporučuji původní vzhled lokace a sladění světla nových postav; plnohodnotné přenasvícení není vstupní podmínkou. [GDGS relighting](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/main/docs/relighting.md)

AI Director dnes pracuje s knihovními ID, bounds, kostrami a náhledy. Pro lokaci potřebuje významové kotvy, například **Sidewalk**, **Shop entrance**, **Chair seat**, **Walkable floor**. Ty mohou být ručně označené nebo získané s asistencí AI, ale musí být spojené s ověřitelnou geometrií. Splatový vzhled sám nezaručuje bezkolizní trasu. [Současná programová nápověda agenta](../../scripts/AI/AiProgramGuide.cs)

## 10. Velikost a přenositelnost

Měřit odděleně velikost na disku, RAM, GPU paměť, čas načtení a počet aktivních pohledů. Komprimovaný soubor se pro vykreslování rozbalí do jiné struktury.

Orientační aritmetický příklad, nikoliv benchmark: klasický PLY se 62 float32 atributy zabere kolem 248 MB na milion splatů před kompresí. Dokumentovaný GDGS Raster layout má 144 B na splat v základních datových texturách, tedy přibližně 144 MB na milion; k tomu přibydou pořadí, pracovní buffery, padding a CPU kopie. [GDGS datový layout](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/main/docs/rendering-backends.md)

Pro interaktivní práci dávají smysl úrovně kvality a odlehčený náhled. Export musí jasně uvést použitou úroveň a nesmí potichu zničit původní asset. Streamovaný SOG/LOD je už existující distribuční cesta, ale není součástí základní podpory každého rendereru. [Formáty PlayCanvas](https://developer.playcanvas.com/user-manual/gaussian-splatting/formats/)

Zvolené importní a renderovací komponenty je třeba ověřit na Windows i budoucích macOS/Linux sestavách. Přímé dekódování SPZ přes oficiální knihovnu může vyžadovat přenosný .NET/native adaptér. První integrace zpracovává hotové splaty, takže nemusí instalovat uživateli trénovací CUDA/PyTorch prostředí.

## 11. Licence relevantních komponent

| Komponenta | Ověřený základ | Dopad na návrh |
|---|---|---|
| GDGS | MIT | Vhodný kandidát k úpravám, s uchováním vlastních i převzatých oznámení. |
| Niantic SPZ | MIT | Vhodný základ dekodéru. |
| Brush | Apache-2.0 | Vhodný externí trénovací nástroj, přenosnost podle jeho dokumentace. |
| gsplat | Apache-2.0 | Užitečná implementační/reference cesta, nejde automaticky o Godot renderer. |
| Původní INRIA Gaussian Splatting | Vlastní licence omezující použití na výzkum/evaluaci a vyžadující souhlas pro komerční použití | Nepřebírat referenční implementaci jako běžnou permissive dependency. |
| SHARP model | Výzkumná licence, omezení produktového/komerčního použití | Nezařazovat váhy jako výchozí produktovou funkci. |

[GDGS licence](https://github.com/ReconWorldLab/godot-gaussian-splatting/blob/main/LICENSE), [SPZ licence](https://github.com/nianticlabs/spz/blob/main/LICENSE), [Brush licence](https://github.com/ArthurBrussee/brush/blob/main/LICENSE), [gsplat licence](https://github.com/nerfstudio-project/gsplat/blob/main/LICENSE), [INRIA licence](https://github.com/graphdeco-inria/gaussian-splatting/blob/main/LICENSE.md), [SHARP model licence](https://github.com/apple-aiml-research/ml-sharp/blob/main/LICENSE_MODEL)

Licence rendereru, dekodéru, trénovacích vah, vstupních fotografií a samotného assetu jsou rozdílné věci. Konkrétní knihovní skeny se proto posuzují podle vlastních práv a původu; přípona SPZ/PLY sama neurčuje licenci obsahu.

## 12. Etapy a podmínky pokračování

### A. Izolovaný technický prototyp

- Jedna místnost a jedna exteriérová lokace, nejprve Gaussian PLY.
- GDGS Raster při zachování Compatibility.
- Jeden rigovaný člověk, jedna překážka, pracovní pohled a samostatná kamera.
- Vlastní synchronizace pro export a první proxy depth.
- Bez změn hlavní vydané aplikace, dokud neprojdou testy níže.

### B. Použitelná první integrace

- Přímý uživatelský import PLY a SPZ; podle ověření také SOG v2 a nekomprimovaný GS-GLB.
- Location asset, kalibrace, cache, Save/Save As, Undo/Redo a portable projekt.
- Scéna, výběr, gizmo, kamery, RGB/geometry-depth/pose.
- Doplnění `shot` manifestu a prostorového kontextu pro AI Director v GoPrevis i přijímající Director ve Vividii.
- Jedna hlavní splatová lokace jako ověřený základ. Překrývající se více-splatové objekty vyžadují samostatnou zkoušku globálního řazení.

### C. Další rozvoj podle výsledku

LOD/streamování, náročnější hybrid depth, kontaktní stíny, více lokací, automatická příprava proxy, jemnější čištění, rigidně animované splatové rekvizity. 4DGS a rigované splatové avatary řešit až jako vlastní funkční oblast.

### Ověřovací matice

| Test | Co musí prokázat |
|---|---|
| Stejný asset z PLY/SPZ/SOG/GS-GLB | Shodné měřítko, orientace a poloha proti známému referenčnímu bodu; odpovídající barevný profil. |
| Editor a preview proti sobě | Oba pohledy správné současně, bez závislosti na tom, která kamera se naposledy pohnula. |
| Opakovaný export stejného času | Stejný výsledek po dopředném i zpětném scrubu, bez nedokončeného řazení. |
| Člověk před a za zdí | Souhlas RGB a viditelnosti pose; zvolený depth nezaměňuje barevné pixely za vzdálenost. |
| Sednutí a chůze po podlaze | Proxy, metry a umístění odpovídají záměru; případná chyba skenu je měřitelná. |
| 16:9 a 9:16, různé lens, 12/24/30 fps | Stejné souřadnice, aspect a čas ve všech passech. |
| 1M / 3M / 6M splatů | Naměřená RAM/VRAM, čas importu, odezva, náhled a export; bez extrapolace jediného FPS čísla. |
| Save As, restart, přesun projektu | Obnovení lokace a proxy bez závislosti na editorových importech a původní absolutní cestě. |
| Navazující AI video A/B | Stejný popis a srovnatelné řízení; porovnat držení lokace, kamery a akcí. Tento test není zatím proveden. |

**Rozhodovací bod:** pokračovat do první produktové integrace, pokud současně fungují více kamer, opakovatelný export a prostorové podklady. Pokud se podaří pouze hezky vykreslit scan v jednom viewportu, máme demonstrátor rendereru, ne dokončenou pipeline GoPrevis.

## 13. Co zůstává neověřené

- Skutečný výkon a kompatibilita GDGS v našem Godotu 4.7.2 .NET na konkrétních sestavách.
- Cena opravy více pohledů a deterministického řazení po změření reálných dat.
- Přesnost automaticky vytvořené proxy na dveřích, židlích, vegetaci a skle.
- Výsledek AI video A/B; vyšší kvalita vstupu sama nezaručuje dodržení záběru generátorem.
- Rozsah dalších formátových variant od konkrétních dodavatelů.

Relevantní upstream snapshoty při výzkumu: GDGS main `c22024b33a24e06d8629c654825fabd0485b2dba`, poslední release `v3.3.0` z 30. 7. 2026; glTF main `1c84b58ba3338be4731ea546fa4138dcbb93d42d`. Při implementaci zafixovat konkrétní revize, nenačítat automaticky proměnlivý `main`.

Výzkum nepřidal do aplikace importer, renderer ani žádnou externí závislost. Pokud Petr práci později obnoví, vhodným prvním výstupem bude malý funkční experiment ověřující celou cestu od jednoho splatového souboru až po shodné color/depth/pose snímky a manifest. Nyní se tento experiment ani integrace nezahajují.
