# KoreEngine — Guide de l'éditeur

> Documentation basée sur l'archive du **18/10/2026**.

## 1. Démarrage et projets

* **Création via Kore Engine Hub** : cliquez sur **Nouveau projet**, renseignez un nom d'identifiant C# valide (`[A-Za-z_][A-Za-z0-9_]*`) et choisissez un dossier parent.
* **Prérequis** : `KoreEngine.Runtime` et `KoreEngine.Editor` doivent avoir été compilés au moins une fois (`dotnet build KoreEngine.slnx`), faute de quoi le Hub bloque la création.
* **Éditeur intégré** : chaque projet généré embarque son propre éditeur (boutons **Play / Pause / Stop** dans la même fenêtre). Pour produire un exécutable joueur sans éditeur, utilisez le bouton **Build** de la toolbar.

---

## 2. Interface et panels

| Zone / Panel | Fonction principale |
| --- | --- |
| **Hierarchy** | Affiche le nom de la scène et l'arborescence de ses `GameObject`. |
| **Inspector** | Édite le nom de l'objet sélectionné, ses composants (`Transform` en tête) et le bouton *Add Component*. |
| **Project** | Explore **Assets** (modifiable) et **Packages** (lecture seule) avec arbre de dossiers et grille d'icônes. |
| **Console** | Filtre les logs (*Info*, *Warning*, *Error*, *Sucess*), recherche, *Auto-scroll*, *Clear* ; double-clic sur une erreur de script pour ouvrir Visual Studio à la bonne ligne. |
| **Scene** | Vue d'édition centrée sur l'`EditorCamera` avec gizmos et sélection au clic. |
| **Game** | Aperçu joueur via la caméra de la scène et sa couleur de fond. |

> **Gestion des panels (`Window`)** : les panels sont dockables (disposition sauvée dans `imgui.ini`, état ouvert/fermé dans `Library/panels.txt`). Fermer un panel avec **×** ou via le menu **Window** suspend son rendu (fermer *Game* ne stoppe pas la simulation *Play*). `Show All Panels` réouvre l'ensemble des vues.

---

## 3. Toolbar, raccourcis et navigation

### Contrôles de la toolbar

* **World / Local** (gauche) : bascule l'espace des gizmos ; un indicateur jaune signale une recompilation de scripts en cours.
* **Play / Stop** (centre) : *Play* sauvegarde la scène, lance `Start()` et verrouille la sauvegarde ; *Stop* recharge la scène sauvegardée et quitte le mode simulation.
* **Pause / Step** (centre) : *Pause* gèle `Update()` tout en gardant le rendu et l'édition actifs ; *Step* avance d'une frame en mode pause.
* **Build** (droite) : publie un build joueur *self-contained* (Release, plateforme courante) dans `{projet}/Build/` et copie `Assets/` et `Packages/` à côté (libellé *Building...* pendant l'export, résultat dans la Console).

### Raccourcis et navigation

| Raccourci / Geste | Action |
| --- | --- |
| `Ctrl+S` | Sauvegarder la scène courante |
| `Ctrl+R` | Réinitialiser la position et le zoom de l'`EditorCamera` |
| `W` / `E` / `R` | Gizmos **Move** / **Rotate** / **Scale** |
| `F` | Centrer l'`EditorCamera` sur l'objet sélectionné |
| `Suppr` | Supprimer l'objet sélectionné |
| **Clic molette + drag** | Panoramique (*Pan*) dans le Scene view |
| **Ctrl + molette** | Zoom (`0.05` à `20`) centré sur le curseur dans le Scene view |

* Les raccourcis sont inactifs lorsqu'un champ texte a le focus.
* *À noter* : la fenêtre **Help > Keyboard Shortcuts** n'affiche actuellement que 5 raccourcis (`Ctrl+R`, `Ctrl+S`, `W`, `E`, `R`) sans `F` ni `Suppr`.
* Le Scene view conserve l'`EditorCamera` et les gizmos actifs même pendant le mode *Play*.

---

## 4. Game view, sélection et gizmos

* **Résolutions du Game view** : **Free** (suit la taille du panneau) ou **1920x1080**, **1280x720**, **1024x768** (échelle à ratio conservé avec bandes noires). L'UI (`UIButton`) est interactive sur le Game view uniquement en mode *Play*.
* **Sélection d'objets** : clic dans la *Hierarchy*, clic dans le vide pour désélectionner, ou clic dans le *Scene view* sur un objet possédant un `Collider` ou un `SpriteRenderer` (les objets purement logiques, caméras ou UI se sélectionnent via la *Hierarchy*).
* **Gizmos de Transform** :
  * *Move* (`W`) : axe X rouge, axe Y vert, poignée centrale blanche (déplacement libre).
  * *Scale* (`R`) : mêmes couleurs avec poignées carrées ; poignée centrale pour mise à l'échelle uniforme.
  * *Rotate* (`E`) : anneau orange.
* **Gizmos de Caméra** : cadre de vision (gris par défaut, **blanc épais** si l'objet est sélectionné), icône de caméra (`Editor/Icons/camera.png` ou croix de secours) et nom en haut à gauche. Non cliquable directement dans la vue.
* **Overlay de Collider** : affiche la forme réelle (boîte orientée, cercle, capsule) en vert (ou jaune si *trigger*), plus l'**AABB englobante** semi-transparente lorsque la forme diffère de son AABB.

---

## 5. Scènes, prefabs, skybox et inspector

### Hierarchy et Prefabs

* **Actions contextuelles** : clic droit sur un objet (*Rename*, *Create* enfant, *Duplicate*, *Create Prefab*, *Delete* avec enfants) ou dans le vide (*Create* racine, *Instantiate Prefab*, *Save Scene*).
* **Drag-and-drop** : reparente un objet sur un autre ou le ramène à la racine dans l'espace vide.
* **Création rapide (*Create*)** : *Empty*, *Camera*, *Sprite*, *Physics Object* (`PhysicsBody` + `Collider`), *UI Canvas*, *UI Button*, *UI Image*.
* **Prefabs (`.kprefab`)** : créés via *Create Prefab* dans `Assets/Prefabs/{Name}.kprefab` et instanciés depuis la *Hierarchy* ou le *Project Panel*.

### Réglages de scène et Skybox

Cliquez sur le **nom de la scène** en haut de la *Hierarchy* pour ouvrir ses réglages globaux dans l'Inspector :

* **6 faces cubemap** (images carrées `.png` ou `.bmp` de même taille) : **Right** (`+X`), **Left** (`-X`), **Top** (`+Y`), **Bottom** (`-Y`), **Front** (`+Z`), **Back** (`-Z`).
* **Paramètres** : *Tint* (multiplicateur de couleur), *Rotation* (en degrés autour de l'axe vertical) et *Clear skybox*.
* **Conditions d'affichage** : rendu uniquement lorsque les **6 faces** sont assignées et avec une caméra en **perspective** (Game view, Scene view 3D, aperçu Timeline ; pas en 2D orthographique). Si un fichier image est modifié sur disque, réassignez la face ou rechargez la scène.

### Inspector et `KoreEvent`

* Affiche le nom, `Transform` (non supprimable, `[UnremovableComponent]`) et les composants dépliables (*Remove Component* via clic droit si autorisé).
* Les champs suivent `GetInspectorFields()` ou l'auto-draw par réflexion (`[HideInInspector]`, `[NonSerialized]`, `[Range(min, max)]`), avec pickers dédiés pour textures, audio, `GameObject` et `Component`.
* **Édition d'un `KoreEvent`** : chaque listener associe **Object** (résolu **par nom** — attention aux doublons et aux renommages), **Component**, **Method** (`public void` à 0 ou 1 paramètre `string`/`int`/`float`/`bool`, hors `object`) et **Arg**.

---

## 6. Project panel, hot-reload, audio et fermeture

* **Project Panel** : double-clic ouvre une scène, instancie un prefab ou lance l'éditeur externe pour un script ; clic droit propose notamment **Set as Startup Scene** (`Assets/ProjectSettings.txt`), *Create* (*Folder*, *C# Script* avec `[UserScript]`, *Scene*) et *Refresh*. Renommer un `.cs` tente aussi de renommer sa classe unique si le nom correspond.
* **Hot-reload des scripts** : après ~1,5 s sans modification d'un `.cs` sous `Assets/`, Roslyn recompile ; en cas de succès, la scène est sauvegardée puis rechargée et *Add Component* est rescanné.
* **Audio (`AudioSource`)** : expose clip, *Volume*, *Pitch*, *Loop*, *Spatial 2D*, *Play On Start*, statut et boutons *Play / Stop* directement dans l'Inspector.
* **Fermeture** : demande confirmation (*« Are you sure you want to quit Kore Engine? »*), sans alerte spécifique sur les modifications non sauvegardées.