# Purge Linux · préversion 0.1.0-preview.2

Application de bureau Avalonia pour les sessions Linux x64 et ARM64 avec X11 ou XWayland. Utiliser un compte ordinaire. L’application refuse de fonctionner en mode interactif en tant que root.

## Installation locale

Depuis le dossier qui contient les six archives, contrôler les sommes avec `sha256sum -c SHA256SUMS.txt`. Choisir le format correspondant au système et à l’architecture. Remplacer x64 par arm64 pour une machine Linux ARM64.

```sh
# Ubuntu et Zorin OS
sudo apt install ./Purge-0.1.0-preview.2-linux-x64.deb

# Fedora Workstation
sudo dnf install ./Purge-0.1.0-preview.2-linux-x64.rpm

# Variante portable, sans installation
tar -xzf Purge-0.1.0-preview.2-linux-x64.tar.gz
./purge-linux/Purge.Linux
```

Le paquet installe le lanceur Purge dans le menu du bureau. Le runtime .NET est fourni. La version portable nécessite les bibliothèques du bureau dont X11, fontconfig, ICU et GIO. Aucun remplacement de la corbeille par une suppression définitive.

## Périmètre

- Le scanner part du dossier personnel réel et conserve les noms localisés. Le sélecteur permet de cibler un sous-dossier visible ou un volume monté sous /mnt, /media ou /run/media. Ces volumes externes sont analysés en lecture seule. Les fichiers cachés sont ignorés hors emplacements connus. Les liens symboliques, fichiers spéciaux et fichiers à plusieurs liens sont écartés des candidats au nettoyage. Les fichiers du système et les caches APT et DNF restent hors du nettoyage.
- Les caches courants sont recherchés dans XDG_CACHE_HOME, par défaut ~/.cache. Les caches Flatpak sous ~/.var/app et Snap sous ~/snap sont en consultation uniquement. Les lanceurs proviennent des répertoires XDG, Flatpak et Snap. Un lanceur ne garantit pas qu’un paquet est installé ou actif.
- Les dossiers de projets sont mesurés en lecture seule. Les fichiers volumineux et les doublons exigent une sélection puis une confirmation. La comparaison des doublons utilise la taille, un échantillon, le SHA-256 complet et une relecture avant déplacement. La copie conservée est exclue de la sélection. Les dossiers synchronisés portant des noms personnalisés peuvent être inclus. Un déplacement local peut se répercuter sur un fournisseur cloud.
- Les paramètres, les 50 dernières opérations et les totaux des nettoyages réussis restent dans XDG_CONFIG_HOME/purge-linux/settings.json. Le délai des caches est de 7, 30 ou 90 jours. Le seuil des fichiers volumineux est de 10, 100 ou 500 Mo, celui des doublons est de 1 Mo.
- La carte représente les volumes logiques des dossiers analysés et permet de descendre dans les dossiers. Elle n’inclut pas les fichiers non accessibles. Une analyse de sous-dossier remplace la précédente. Le bouton de réinitialisation revient au dossier personnel.
- Les vues grille et liste présentent les lanceurs. Gérer ouvre une fiche dans la logithèque si un identifiant compatible est disponible. Le retrait d’un paquet reste sous le contrôle de la logithèque et n’est jamais lancé en arrière-plan.
- Les modifications du démarrage XDG restent dans la configuration de l’utilisateur. Pour une entrée système, Purge crée une surcharge locale désactivée et ne touche pas à /etc. Les outils de maintenance utilisent les commandes installées pour les polices, les associations MIME, Disques de GNOME et la corbeille.
- L’interface propose le thème système, clair ou sombre, le français et l’anglais. Le rappel périodique propose une analyse à l’ouverture ou lorsque la fenêtre redevient active. Le bilan par mois exporte une image PNG. Le bilan compte les fichiers déplacés et ne mesure pas l’espace réellement récupéré.
- Cette préversion ne propose pas de nettoyage de projets, de suppression de restes d’applications, d’intégration cloud native, de nettoyage automatique ni de contrôle de plusieurs volumes simultanément. Un environnement de bureau peut masquer certaines entrées XDG ou ne pas fournir la logithèque attendue.

## Construction et tests

Le projet WinUI exclut Linux de sa compilation. Le projet Linux inclut les sources de parcours, mesure et vérification des doublons de Services par référence, avec ses propres adaptateurs de chemins. Aucun paquet Avalonia n’est ajouté au projet Windows.

Depuis la racine avec .NET 10, Python 3.11+ et nFPM 2.49.2 dans le PATH, publier dans des dossiers de sortie neufs.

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
