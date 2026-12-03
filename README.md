# WampAssistant

Assistant Windows x64 pour installer WampServer, ajouter des versions de PHP ou d’Apache et configurer les extensions PHP pour SQL Server.

## Distribution

Distribue le fichier `WampAssistant.exe` depuis les [versions publiées](../../releases). L’application se lance seule sous Windows x64 avec .NET Framework. Une connexion Internet est nécessaire pour consulter le catalogue et télécharger les composants. Windows demande les droits administrateur pour lancer les installateurs qui en ont besoin.

## Utilisation

1. Télécharge `WampAssistant.exe` dans les [versions publiées](../../releases) et lance-le.
2. Vérifie le dossier détecté ou sélectionne une installation existante. Sur une machine sans WampServer, sélectionne le paquet d’installation complète.
3. Sélectionne le paquet à installer ou choisis une version PHP pour configurer `cacert.pem` ou ajouter les pilotes SQL Server.

Les paquets téléchargés sont vérifiés par SHA-256. Après avoir ajouté une version de PHP ou d’Apache, sélectionne-la dans le menu de WampServer si tu souhaites l’activer.

L’installation automatique de `sqlsrv` et `pdo_sqlsrv` prend en charge PHP 7.4 et 8.0 à 8.6 en x64 Thread Safe. Si un pilote ODBC compatible est déjà présent, l’assistant le réutilise. Sinon, il affiche la licence d’ODBC 18 et installe le pilote après acceptation.

Le bouton **Activer la veille** programme une vérification à midi pendant ta session Windows. Chaque compte Windows active sa propre veille. La tâche utilise une copie dédiée dans `%LOCALAPPDATA%\WampAssistant\Watcher`. Tu peux déplacer l’EXE principal. Au lancement de l’assistant, une tâche existante est redirigée vers cette copie. Les installations demandent une confirmation.

## Compilation locale

Sous Windows x64, exécute `./Build.ps1` dans PowerShell. Le script utilise le compilateur .NET Framework installé avec Windows et produit `WampAssistant.exe` dans ce dossier.
