# Revue Windows du 14 décembre 2026

Base Windows edafa16. La première passe utilisait 0a05ed4. La seconde compare les sources et captures du [commit 054ee31](https://github.com/jithin-sabu/purge-app/tree/054ee31ffbe0a111627611279da7de9c813bd71c), après la version 1.21.1.
Comparaison des sources disponibles, sans décompilation. Les identifiants ci-dessous renvoient aux fichiers et aux tests du dépôt.

| Repère | Observation et correction | Contrôle ou limite |
| --- | --- | --- |
| W1 | Services/DeletionSafetyPolicy.cs et RecycleBin.cs refusent les chemins ambigus, les parents de dossiers protégés et les jonctions avant appel au Shell. Comparaison avec purge/Services/DeletionSafetyPolicy.swift. | Tests/ScopeTests.cs. La vérification et le déplacement Windows restent deux opérations distinctes. |
| W2 | Services/ScanFiles.cs et DuplicateAndAiScanner.cs distinguent échantillon et empreinte complète. DuplicateFileVerifier.cs refuse une copie à conserver disparue ou ouverte en écriture. | Tests/ScannerTests.cs et FolderAndTrashTests.cs. La sélection manuelle de toutes les copies reste autorisée après confirmation. |
| W3 | ViewModels/PurgeStore.cs et PurgeStore+ScopeCache.cs reprennent les catégories manquantes et datent le cache des gros fichiers indépendamment. La version 3 ignore les anciens caches. | Tests/ScopeIntegrationProbe.cs vérifie la réinitialisation en cours d’analyse sur données synthétiques. Changement de volume physique à vérifier. |
| W4 | Views/DeletionConfirmDialog.cs présente la liste paginée et vérifie les chemins et le contexte après confirmation. Référence purge/Views/DeletionConfirmSheet.swift. | Revue de code. À tester sur écran étroit et avec un compte OneDrive réel. Le vidage automatique est persistant et inclut les anciens éléments de la Corbeille. |
| W5 | Views/UninstallReviewDialog.cs et ViewModels/PurgeStore+Uninstall.cs limitent le nettoyage facultatif aux correspondances exactes après disparition de l’enregistrement. Les dossiers partagés connus sont ignorés et le verrou est relâché avant actualisation. | Revue de code. Vérifier en machine virtuelle un désinstalleur annulé, un dossier partagé et un désinstalleur lançant un processus enfant. |
| W6 | Models et ViewModels utilisent les propriétés partielles du générateur MVVM. Les listes filtrées sont remplacées en bloc. | Compilation x64 et essai WinUI avec données de test. Aucun gain de temps chiffré. |

## Correspondance avec les évolutions de Purge

| Repère | Référence macOS | Résultat Windows et vérification |
| --- | --- | --- |
| P1 | Assets/github-hero.png et Assets/readme | Barre latérale, réglages en bas, filtres arrondis, icônes, lignes et graphique par catégorie. Captures WinUI avec données fictives en français. Le stockage utilisé et disponible provient du volume. Les segments internes restent des estimations susceptibles de se recouper. |
| P2 | Large Files, 6e5c45b et 92d641b | Dossiers ajoutés, recherche, tri, choix de la copie à garder, aperçu des images et vidéos locales si Windows fournit une miniature. Transfert limité à un autre volume NTFS local. Copie sans écrasement, comparaison avant recyclage, historique. Tests locaux de collision, modification de source et refus du même volume. Le scénario complet avec retrait du disque reste à vérifier. |
| P3 | Dev Tools, 054ee31 et 86a2539 | Les dossiers ajoutés sont parcourus sur 12 niveaux. Avec le filtre d’ancienneté, les sorties récentes ciblées dès 100 Mo demandent une vérification. Les versions antérieures de nvm, pyenv-win, Android Build Tools et NDK restent en lecture seule. Les worktrees enregistrés et modifiés sont protégés. Pas de consultation distante des pull requests. Les verrous Git, Next.js et Android couvrent certains usages en cours, sans détecter tous les processus actifs. |
| P4 | Carte, cc39b48 et dfb0c9c | FileSystemWatcher surveille le dossier ouvert. Essai de création dans un dossier temporaire avec recherche active. Pas de surveillance permanente de tous les disques. |
| P5 | Planification 3b1f0aa, historique 4d8dd15 et bilan 4e13591 | Aperçu et approbation initiale, réapprobation après modification du périmètre, détails et comparaison des mois par année. Conservation des totaux après rotation des 100 entrées récentes. Carte annuelle exportable en PNG ou copiable localement. Le raccourci saisonnier apparaît en décembre et janvier à partir de dix nettoyages et 5 Go. Le Planificateur de tâches réel n’a pas été activé. |
| P6 | Assets/readme/uninstaller.png, 427b85c | Choix des applications et des dossiers exacts, indication des éléments conservés, nouvelle vérification après désinstallation. Deux applications fictives vérifient le refus d’un dossier partagé. Windows délègue au désinstalleur déclaré. Le mode silencieux et chaque dossier résiduel sont décochés par défaut. Les services et tâches de démarrage ne sont pas supprimés automatiquement. |
| P7 | AIModelScanPolicy.swift, 16ac43a | Détection des deux dossiers de modèles locaux de Chrome. Contrôle du navigateur et des fichiers ouverts avant recyclage. Ollama affiche un résultat par manifeste avec les octets propres à chaque modèle. Les couches partagées ne sont jamais sélectionnées. Les modèles sous le seuil de taille peuvent rester hors filtre. Un inventaire incomplet interrompt la détection. Aucune suppression réelle testée. |
| P8 | Stockage cloud | OneDrive remplace iCloud. Les fichiers synchronisés sont exclus du nettoyage depuis Fichiers volumineux. La page OneDrive garde sa propre confirmation de suppression synchronisée. Les fichiers épinglés ou modifiés depuis moins de cinq minutes sont exclus de la libération locale. Une demande de libération n’est comptabilisée qu’après observation des attributs en ligne. Le test utilise un fichier épinglé simulé. |
| P9 | Fonctions propres au Mac | Apple Intelligence, Time Machine, Xcode, bibliothèques Logic et les services système Apple ne sont pas portés. Windows conserve OneDrive, Optimisation et ses contrôles de fenêtre. Langues disponibles en français et en anglais. |

## Troisième passe · navigation et présentation

| Repère | Sources comparées | Résultat observé ou limite |
| --- | --- | --- |
| P10 | AppStyle.swift, ScanListKeyboard.swift, MainWindow+ScanKeys.cs | Avec le focus sur une ligne, les flèches déplacent le focus natif. Entrée ou X bascule la sélection et Ctrl+C copie le chemin. Espace ouvre l’aperçu sur un fichier volumineux. Ctrl+A sélectionne les résultats visibles dans les caches et fichiers volumineux. Ces actions respectent les lignes protégées. Les tests portent sur les gestionnaires et non sur chaque événement clavier physique. |
| P11 | DevModeView+Projects.swift, DevModels.cs, GitWorktreeInspector.cs | Une carte dépliable par projet agrège les dossiers visibles. La prudence la plus élevée prévaut. Les pointeurs Git incomplets et les verrous actifs sont protégés. |
| P12 | EverythingElseMap.swift, EverythingElseView+Map.cs | Les tuiles de même catégorie ont un cadre commun. Les tailles estimées restent signalées. |
| P13 | CustomCleaningIntervalSheet.swift, SettingsView+Schedule.cs | Fréquence de 1 à 365 jours, semaines ou mois de 30 jours. Les tests couvrent les bornes, le report de la date après exécution et le remplacement du calendrier. Windows utilise le Planificateur à midi. La tâche émet uniquement un rappel. Purge vérifie les échéances au retour au premier plan et interrompt les déplacements suivants en cas de perte de focus. Un déplacement déjà lancé peut se terminer. |
| P14 | AboutView.swift, AboutView.xaml.cs, MainWindow+RecycleBin.cs | Le cumul des déplacements connus vers la Corbeille exclut les opérations de maintenance et les désinstallations. Les actions du menu de notification appellent les mêmes confirmations que la fenêtre principale. Vérification de code sans vidage réel. |
| P15 | Assets/readme et captures WinUI | La galerie locale associe quatre visuels publiés aux écrans Windows correspondants. Pour le désinstalleur, la référence montre une confirmation, Windows présente la liste. La galerie ne mesure pas une identité pixel par pixel. |
| P16 | DeletedAppWatcher.cs, MainWindow+DeletedApps.cs | Surveillance facultative pendant que Purge reste ouvert. Deux relevés consécutifs doivent confirmer la disparition. Les dossiers candidats sont décochés et soumis à vérification. Aucun essai sur une désinstallation réelle. |

## Reproduire

Avec le SDK .NET 10 et les dépendances restaurées, depuis PurgeWin, exécuter dans PowerShell

~~~powershell
dotnet run --project Tests/UpdateTests.csproj
dotnet publish PurgeWin.csproj -c Release -r win-x64 -p:Platform=x64 -o artifacts/review-win-x64
dotnet build PurgeWin.csproj -c Debug -p:Platform=x64 -p:UxTest=true
$env:PURGE_TEST_DATA_ROOT = (New-Item -ItemType Directory -Path "artifacts/fixture-$([guid]::NewGuid())").FullName
Set-Content "$env:PURGE_TEST_DATA_ROOT/settings.json" '{"AutoCheckUpdates":false}'
Start-Process 'bin/x64/Debug/net10.0-windows10.0.19041.0/win-x64/Purge.exe' -ArgumentList '--selftest','--scope-probe','--fixture-only','--capture-fixture' -Wait
Get-Content "$env:PURGE_TEST_DATA_ROOT/scope-probe.json"
~~~

La suite console a validé 113 contrôles. Les 31 contrôles WinUI x64 couvrent notamment la protection des dossiers partagés et des fichiers épinglés, le verrou apparu après analyse, la mise à jour de la carte, la rotation de l’historique, le changement de périmètre planifié, le report d’une heure, les seuils du bilan, les disparitions et réinstallations simulées, le filtre des doublons, la conservation d’une copie, le changement de contexte et le passage entre les vues, thèmes et langues sans exception. Les 16 captures couvrent les onglets principaux, les vues du désinstalleur, la carte et l’accueil en français, ainsi que la vue d’ensemble en anglais et thème clair. Les combinaisons de thèmes, de langues, de résolutions et de fenêtres modales ne sont pas toutes vérifiées. Aucun nettoyage de données personnelles, vidage de Corbeille, désinstallation réelle, installation de mise à jour ou déploiement. Les trois versions Release x64, x86 et ARM64 ont été compilées. Seule la version de test x64 a été lancée. Les archives sont des préversions locales sans installation ni changement de numéro de version.
