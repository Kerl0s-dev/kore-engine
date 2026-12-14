# KoreEngine — Hub et pipeline de build

> **Référence technique** — Basé sur le code source du **18/10/2026**.
>
> *Remplace l'ancienne documentation décrivant un Hub WPF avec bouton Import et menu « Refresh Dependencies » : le Hub a été entièrement réécrit en **SDL3**.*

## 1. Architecture du Hub (`KoreEngine.Hub`)

**KoreEngine.Hub** est une application **SDL3 pure** *(SDL3, SDL3_image, SDL3_ttf)* sans WPF ni ImGui : un mini-toolkit maison dessine directement sur `SDL_Renderer`.

* **Fenêtrage & Ressources** : Fenêtre redimensionnable (`960×540` min.), décorations natives de l'OS, police monospace embarquée (`Fonts/RobotoMono-VariableFont_wght.ttf` copiée à côté de l'exécutable) et paquets natifs Windows/Linux.
* **Isolation complète** : Le Hub ne référence ni `KoreEngine.Runtime.dll` ni `KoreEngine.Editor.dll` ; il génère des fichiers texte et pilote `dotnet` en sous-processus.

### Interface et architecture UI

* **Écran principal** :
  * **`ProjectList`** : Affiche nom, chemin, version du moteur, taille du dossier *(calculés en arrière-plan)* et date de dernière ouverture. Sélection au clic, **ouverture au double-clic**, défilement à la molette et nettoyage automatique des dossiers supprimés.
  * **Actions** : **Nouveau projet** et **Ouvrir** *(la resynchronisation des dépendances étant automatique à l'ouverture, il n'y a plus de bouton Import)*. Une barre de statut indique le résultat de la dernière opération.
* **Toolkit UI** : `HubWindow` *(boucle et file d'attente du thread principal)* pilote un `UiContext` (`TextCache`, `ImageCache`, entrées) et des `Widget` (`Label`, `ImageBox`, `Button`, `TextInput` monospace, `ProjectList`, `NewProjectDialog`, `LoadingDialog`). Les tâches longues s'exécutent en arrière-plan et reviennent via `RunOnMain`.

### Stockage local & Détection du moteur

| Composant | Rôle |
| --- | --- |
| `hub_settings.json` | Stocke `EngineDir` et `LastProjectsDir` sous `ApplicationData/KoreEngine/` (`HubSettingsStore`). |
| `recent_projects.json` | Liste des projets récents (`RecentProjectsStore` ; retourne une liste vide si corrompu). |
| `EngineLocator` | Utilise `EngineDir` ou remonte l'arborescence depuis `AppContext.BaseDirectory` jusqu'à `KoreEngine.slnx`, en vérifiant `KoreEngine.Runtime.csproj` et `KoreEngine.Editor.csproj`. |

## 2. Création et lancement de projet

### Création (`NewProjectDialog` → `ProjectScaffolder.Create`)

Demande un identifiant C# valide (`[A-Za-z_][A-Za-z0-9_]*`) et un dossier parent vide, vérifie que `Runtime.dll` et `Editor.dll` sont déjà compilées *(préférence Release sur Debug via `ResolveEngineOutputDir`)*, puis génère l'arborescence *(sans lancer l'éditeur immédiatement)* :

| Fichier / Dossier généré | Rôle |
| --- | --- |
| `Program.cs` | Point d'entrée éditeur : `new EditorWindow(name, 1280, 720).Run()`. |
| `{name}.csproj` | Projet éditeur/jeu référençant `Runtime.dll` et `Editor.dll` en `HintPath` *(exclut `Assets/**/*.cs` compilés par Roslyn et `Player/**/*.cs`)*. |
| `{name}.Scripts.csproj` | Projet dédié à l'IntelliSense des scripts *(référence uniquement `Runtime.dll`)*, produit `{name}.Scripts.dll`. |
| `Player/Program.cs` & `.csproj` | Projet headless (`GameLoop`, sans ImGui) pour l'export joueur. |
| `{name}.sln` | Regroupe les trois projets *(Jeu/Éditeur, Scripts, Player)*. |
| `icon.ico`, `imgui.ini`, `Editor/Icons/*` | Ressources et icônes de l'éditeur copiées depuis le moteur. |

`CopyEngineDependencies` copie ensuite les DLL tierces *(ImGui.NET, Roslyn…)* et les binaires natifs de l'OS courant à côté de l'exécutable dans `bin/Debug/net10.0`.

> **⚠️ Dossier `Packages/` manquant à la création**
> `ProjectScaffolder.WritePackages` existe mais **n'est pas appelée** par `Create` *(et le dossier `Packages/` est absent du moteur dans cette archive)*. Un nouveau projet n'a donc pas de dossier `Packages/` tant que le panneau Projet n'en crée pas un vide à l'ouverture.

### Lancement (`EditorLauncher.OpenProject`)

Exécuté hors du thread de rendu avec suivi dans `LoadingDialog` *(via `DotnetRunner`)* :

1. **Synchronisation** : `ProjectScaffolder.RefreshDependencies` met à jour les DLL du moteur dans le projet *(et `Player/`)* si `EngineDir` est connu.
2. **Nettoyage** : `dotnet clean` sur la `.sln` *(non bloquant)*.
3. **Scripts** : `dotnet build -c Debug` sur `{name}.Scripts.csproj` *(bloquant)*.
4. **Publication** : `dotnet publish -c Debug -r {rid} --self-contained true -o bin/Debug/net10.0` sur `{name}.csproj` *(RID supportés : `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64` ; évite l'erreur NETSDK1134 sur la `.sln`)*.
5. **Exécution** : Lance `bin/Debug/net10.0/{name}[.exe]`. Si le processus quitte en erreur sous 4 secondes, `LoadingDialog` affiche le début de la sortie standard *(DLL manquante, etc.)* ; sinon, la date de dernière ouverture est mise à jour.

## 3. Pipeline de build joueur

Trois implémentations coexistent actuellement dans le code base *(toutes copient `Assets/` et `Packages/` à côté de l'exécutable)* :

| Implémentation | État | Particularités |
| --- | --- | --- |
| **`KoreEngine.BuildService`** *(Runtime)* | **Active** *(bouton **Build** de l'éditeur)* | Publie `Player/{name}.Player.csproj` en `Release` (`--self-contained true`) dans `{projet}/Build/`, copie `Assets/` et `Packages/` *(hors `.cs`)*. Un seul build à la fois (`IsBuilding`). |
| **`KoreEngine.Hub.Services.BuildService`** | Non branchée | Publie le même projet `Player`, mais avec `--self-contained false` et `PublishSingleFile=false`. |
| **`KoreEngine.Hub.Services.ProjectBuilder`** | Non branchée | Génère un `Player.csproj` éphémère dans `.player-build/` en `Release` *self-contained*, copie `{name}.Scripts.dll` (+ `.pdb`) et génère un `Program.cs` qui charge l'assembly de scripts et initialise `AudioManager`. **Seul chemin chargeant actuellement les scripts utilisateur.** |

### Séquence de démarrage du `Player/Program.cs` généré

```csharp
SceneManager.ScanAndRegisterScenes();
ProjectSettings.Load();

var loop = new GameLoop("{name}", 1280, 720);   // IMPÉRATIF avant LoadScene

if (startupScene != null)      SceneManager.LoadScene(startupScene);
else if (firstScene != null)   SceneManager.LoadSceneFromFile(firstScene);
else throw new Exception("Aucune scène trouvée dans Assets/ — impossible de démarrer.");

AudioManager.Init();
loop.Run();
AudioManager.Quit();
```

### Contraintes techniques du build

* **Ordre d'initialisation (`GameLoop`)** : `GameLoop` initialise `TextureCache` et met à jour chaque frame `SceneManager.Viewport*`, la souris et `Camera.ViewWidth/Height` via `UpdateViewportState()`. Charger une scène avant `GameLoop` laisse toutes les textures à zéro *(UI et sprites invisibles sans erreur)*.
* **Pas de trimming (`PublishTrimmed`)** : `SceneSerializer` et `ScriptCompiler` reposent sur la réflexion (`Activator.CreateInstance`, scan d'assemblies) ; le trimming casserait le moteur sans configuration dédiée.
* **Résolution des chemins** : Les textures sont enregistrées avec un chemin absolu dans les scènes mais ré-enracinées dynamiquement sur `Assets/` ou `Packages/` via `TextureCache.Resolve` *(rendant le build portable)*. Les clips audio (`AudioSource.ClipPath`) ne passent pas encore par ce résolveur.
* **Choix `self-contained`** : À trancher définitivement avant d'unifier les services de build (`true` dans l'éditeur vs `false` dans le service inutilisé du Hub).