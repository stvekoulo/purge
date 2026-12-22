# Purge Linux · préversion 0.1.0-preview.5

Application de bureau Avalonia pour les sessions Linux x64 et ARM64 avec X11 ou XWayland. Utiliser un compte ordinaire. L’application refuse de fonctionner en mode interactif en tant que root.

## Installation locale

Depuis le dossier qui contient les huit fichiers, contrôler les sommes avec `sha256sum -c SHA256SUMS.txt`. Choisir le format correspondant au système et à l’architecture. Remplacer x64 par arm64 pour une machine Linux ARM64.

```sh
# Ubuntu et Zorin OS
sudo apt install ./Purge-0.1.0-preview.5-linux-x64.deb

# Fedora Workstation
sudo dnf install ./Purge-0.1.0-preview.5-linux-x64.rpm

# AppImage, pour toutes les distributions, sans installation
chmod +x Purge-0.1.0-preview.5-linux-x64.AppImage
./Purge-0.1.0-preview.5-linux-x64.AppImage

# Variante portable, sans installation
tar -xzf Purge-0.1.0-preview.5-linux-x64.tar.gz
./purge-linux/Purge.Linux
```

Le paquet installe le lanceur Purge dans le menu du bureau. Le runtime .NET est fourni. L’AppImage et la version portable nécessitent les bibliothèques du bureau dont X11, fontconfig, ICU et GIO. L’AppImage utilise FUSE, présent sur la plupart des bureaux (`fusermount3` ou `fusermount`) ; sans FUSE, la lancer avec `--appimage-extract-and-run`. Aucun remplacement de la corbeille par une suppression définitive.

## Périmètre

- Le scanner part du dossier personnel réel et conserve les noms localisés. Le sélecteur permet de cibler un sous-dossier visible ou un volume monté sous /mnt, /media ou /run/media (en lecture seule). Les dossiers exclus configurés dans Réglages sont ignorés par l’analyse et protégés de la corbeille. Les liens symboliques, fichiers spéciaux et fichiers à plusieurs liens sont écartés. Les fichiers système et les caches APT/DNF restent hors du nettoyage.
- Le catalogue Linux couvre plus de 30 caches d’applications, navigateurs et outils de développement (Chrome, Chromium, Firefox, Brave, Edge, Vivaldi, Opera, Zen, LibreWolf, VS Code, Cursor, JetBrains, Discord, Slack, Spotify, Obsidian, Steam, pip, uv, npm, pnpm, Yarn, Bun, Cargo, Go, NuGet, Gradle, Playwright, Puppeteer, ccache, Composer, prek, Mesa/NVIDIA/AMD, miniatures, Fontconfig) avec noms et explications FR/EN. Les caches Flatpak (`~/.var/app`) et Snap (`~/snap`) restent en lecture seule.
- Les artefacts de projets (`node_modules`, `target`, `.next`, `.nuxt`, `.turbo`, `dist`, `bin`, `obj`, `.venv`, `__pycache__`, `.gradle`) sont vérifiés par marqueurs de projet et par absence de verrou actif (`.git/index.lock`, `.next/dev/lock`) avant envoi vers la corbeille GIO. Les projets verrouillés restent en lecture seule.
- Les fichiers volumineux proposent des filtres par catégorie (Vidéos, Images, Archives, ISO/Disques, Modèles IA, Documents, Audio), un aperçu local (images et métadonnées), un déplacement vérifié octet par octet, interruptible et sans écrasement, et la détection des modèles IA locaux (Ollama par manifeste avec blobs exclusifs uniquement, Hugging Face Hub, LM Studio, GPT4All, Jan).
- Les doublons sont vérifiés par taille, échantillon, SHA-256 complet et relecture avant déplacement. La copie conservée est protégée et peut être inversée directement dans la liste.
- La barre latérale affiche la taille réelle de la corbeille XDG (`~/.local/share/Trash/files`) et l’interface gère les raccourcis clavier (`Ctrl+R`, `Ctrl+F`, `Ctrl+1..7`, `Ctrl+,`, `Échap`).
- Les paramètres, exclusions, 50 dernières opérations et totaux des nettoyages réussis restent dans `XDG_CONFIG_HOME/purge-linux/settings.json`. Le délai des caches est de 7, 30 ou 90 jours. Le seuil des fichiers volumineux est de 10, 100 ou 500 Mo, celui des doublons est de 1 Mo.
- La carte représente les volumes logiques des dossiers analysés et permet de descendre dans les dossiers. Le bouton ↻ relance l’analyse du dossier personnel. Après un nettoyage, les listes et la carte se mettent à jour sans nouvelle analyse.
- Les vues grille et liste affichent les lanceurs avec leurs noms localisés et icônes `.desktop` (XDG, Flatpak, Snap). Gérer ouvre la fiche dans la logithèque détectée (`gnome-software`, `plasma-discover`, `cosmic-store`, `pamac-manager` ou `gio open appstream://`).
- Les modifications du démarrage XDG restent dans la configuration utilisateur sans toucher `/etc`. La page À propos propose une vérification facultative des mises à jour GitHub adaptée au format utilisé (`.AppImage`, `.deb`, `.rpm` ou `.tar.gz`).
- L’interface propose le thème système, clair ou sombre, le français et l’anglais, le rappel périodique au retour dans l’app et le bilan annuel exportable en PNG haute résolution.
- Les caches d’une application ouverte (navigateurs, éditeurs, Discord, Steam…) sont ignorés jusqu’à sa fermeture. La page Optimisation liste la corbeille et restaure un élément à son emplacement d’origine, sans jamais écraser un fichier.
- Les données Flatpak (`~/.var/app`) et Snap (`~/snap`) d’une application désinstallée sont proposées comme restes, décochées et à vérifier.
- Un nettoyage planifié facultatif (hebdomadaire ou mensuel) passe par un minuteur systemd utilisateur. Il ne déplace que les caches sûrs du catalogue, plus anciens que le délai choisi, et ignore les applications ouvertes. Avec l’AppImage, le minuteur pointe vers le fichier AppImage ; ouvrir une nouvelle version met ce chemin à jour.
- Cette préversion ne propose pas d’intégration cloud native ni de contrôle simultané de plusieurs volumes.

## Construction et tests

Le projet WinUI exclut Linux de sa compilation. Le projet Linux inclut les sources de parcours, mesure et vérification des doublons de Services par référence, avec ses propres adaptateurs de chemins. Aucun paquet Avalonia n’est ajouté au projet Windows.

Sous Windows, un script local exécute les tests, la cross-compilation `linux-x64` / `linux-arm64`, l’empaquetage `.deb`/`.rpm`/`.AppImage`/`.tar.gz` et la vérification binaire :

```powershell
.\scripts\Build-LinuxRelease.ps1
```

Depuis la racine avec .NET 10, Python 3.11+ et nFPM dans le PATH (ou `artifacts/nfpm/nfpm.exe`), publier dans des dossiers de sortie neufs. `Linux/appimage.py` télécharge au premier usage le runtime AppImage officiel (type2-runtime 20251108) et, sous Windows, squashfs-tools-ng 1.3.2, puis vérifie leurs empreintes SHA-256 :

```sh
dotnet restore Linux/Purge.Linux.csproj
for arch in x64 arm64; do
    dotnet publish Linux/Purge.Linux.csproj -c Release -r linux-$arch --self-contained true -p:DebugType=None -o artifacts/purge-linux-$arch
done
python3 Linux/package.py
# Avec bsdtar de libarchive disponible comme tar
python3 Linux/verify.py
```

Pour tester un paquet installé dans une VM de bureau, exécuter `bash Linux/smoke.sh` sans privilèges. En session sans écran, installer Xvfb et xauth ou fournir un affichage X11 via DISPLAY. Le script utilise un dossier temporaire et teste GIO avec un fichier synthétique. Il ne modifie pas les fichiers utilisateurs. Les captures graphiques utilisent des données fictives.

## Références

- [Chemins XDG](https://specifications.freedesktop.org/basedir/) et [démarrage automatique](https://specifications.freedesktop.org/autostart/latest/index.html)
- [Ubuntu et dossiers localisés](https://manpages.ubuntu.com/manpages/bionic/man5/user-dirs.dirs.5.html)
- [Zorin OS et formats de logiciels](https://help.zorin.com/docs/apps-games/install-apps/)
- [Emplacements Snap](https://snapcraft.io/docs/reference/administration/data-locations/) et [conventions Flatpak](https://docs.flatpak.org/en/latest/conventions.html)
- [Fedora et Flatpak](https://docs.fedoraproject.org/en-US/fedora-silverblue/getting-started/)
