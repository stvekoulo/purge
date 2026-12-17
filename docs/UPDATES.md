# Mises à jour intégrées

Le parcours est partagé entre la bannière et la page « À propos ». La version
affichée provient du binaire ; une version identique ou antérieure n'est jamais
proposée.

1. Purge interroge la dernière release GitHub et retient l'installateur de son
   architecture, accompagné de sa signature.
2. L'utilisateur lance le téléchargement et peut l'annuler. Un téléchargement
   sans nouvelle donnée pendant deux minutes s'arrête avec une erreur ; un
   téléchargement lent mais régulier va jusqu'au bout.
3. Purge vérifie la taille, l'empreinte SHA-256 et la signature.
4. « Redémarrer pour mettre à jour » reste au choix de l'utilisateur, et bloqué
   pendant un nettoyage. Le fichier est revérifié juste avant son exécution.
5. L'installateur attend la fermeture de Purge, installe au même emplacement et
   rouvre l'application. Réglages et historique sont conservés.

## Version portable

Une copie sans désinstalleur Inno Setup (`unins*.exe`) est considérée comme
portable. Elle signale les nouvelles versions et ouvre la page des releases :
lancer l'installateur transformerait le dossier portable en installation.

## Signature

Chaque `Purge-<version>-win-<arch>-Setup.exe` est publié avec un fichier `.sig`
(ECDSA P-256). Le texte signé contient le nom du fichier et son empreinte : une
signature valide ne peut pas servir à un autre fichier ou à une autre version.
La clé publique est dans `Services/UpdateSignature.cs`. Sans fichier `.sig`,
aucune mise à jour n'est proposée.

La clé privée reste hors du dépôt. La perdre empêche de publier des mises à jour
acceptées par les versions déjà installées.

## Publier

La compilation est locale. `build-release.ps1` (PowerShell 7.2) produit les
installateurs, les signatures, les archives ZIP et `SHA256SUMS.txt`, puis affiche la
commande `gh release create` à exécuter. Il refuse une version déjà publiée et
des sources non suivies par Git.

## Contrôler

```powershell
dotnet run --project Tests/UpdateTests.csproj
# Après compilation de Tests/UpdateHandoff.Test.iss avec Inno Setup :
.\scripts\Test-UpdateHandoff.ps1
```

`-p:UpdatePreview=true` inclut une simulation réservée aux contrôles visuels :
une fausse version et un téléchargement inerte, jamais installés ni publiés.
