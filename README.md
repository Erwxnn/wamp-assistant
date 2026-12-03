# WampAssistant

Assistant Windows x64 pour installer WampServer, ajouter des versions de PHP ou d’Apache et configurer les extensions PHP pour SQL Server.

## Utilisation

1. Télécharge `WampAssistant.exe` dans les [versions publiées](../../releases) et lance-le.
2. Vérifie le dossier détecté ou sélectionne une installation existante. Sur une machine sans WampServer, sélectionne le paquet d’installation complète.
3. Sélectionne le paquet à installer ou choisis une version PHP pour configurer `cacert.pem` ou ajouter les pilotes SQL Server.

Les paquets téléchargés sont vérifiés par SHA-256. Après avoir ajouté une version de PHP ou d’Apache, sélectionne-la dans le menu de WampServer si tu souhaites l’activer.

L’installation automatique de `sqlsrv` et `pdo_sqlsrv` prend en charge PHP 7.4 et 8.0 à 8.6 en x64 Thread Safe. Si un pilote ODBC compatible est déjà présent, l’assistant le réutilise. Sinon, il affiche la licence d’ODBC 18 et installe le pilote après acceptation.

Le bouton **Activer la veille quotidienne** programme une vérification à midi pendant ta session Windows. Les installations demandent une confirmation.

## Compilation locale

Sous Windows x64, exécute `./Build.ps1` dans PowerShell. Le script utilise le compilateur .NET Framework installé avec Windows et produit `WampAssistant.exe` dans ce dossier.
