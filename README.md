# WampAssistant

Assistant Windows x64 pour installer WampServer, ajouter des versions de PHP ou d’Apache et configurer les extensions PHP pour SQL Server.

## Distribution

Distribue le fichier `WampAssistant.exe` depuis les [versions publiées](../../releases). L’application se lance seule sous Windows x64 avec .NET Framework. Une connexion Internet est nécessaire pour consulter le catalogue et télécharger les composants. Windows demande les droits administrateur pour lancer les installateurs qui en ont besoin.

## Utilisation

1. Télécharge `WampAssistant.exe` dans les [versions publiées](../../releases) et lance-le.
2. Vérifie le dossier détecté ou sélectionne une installation existante. Sur une machine sans WampServer, sélectionne le paquet d’installation complète.
3. Sélectionne le paquet à installer ou choisis une version PHP pour configurer `cacert.pem` ou ajouter les pilotes SQL Server.

Les paquets téléchargés sont vérifiés par SHA-256. Après avoir ajouté une version de PHP ou d’Apache, sélectionne-la dans le menu de WampServer si tu souhaites l’activer.

Avant d’installer WampServer ou un add-on, l’assistant contrôle les redistribuables Visual C++ x86 et x64. L’installation complète vérifie aussi VC++ 2010 SP1, 2012 Update 4 et 2013 Update 5. Il applique le minimum publié pour le paquet ou la version v14 proposée dans le catalogue WampServer. Les runtimes manquants sont téléchargés depuis ce catalogue et vérifiés par SHA-256 avant installation.

Si un installateur demande un redémarrage, l’assistant enregistre la reprise puis demande ton accord. Tu peux choisir de redémarrer plus tard. Une installation lancée depuis l’interface reprend à la prochaine ouverture de session après un redémarrage. Windows peut redemander les droits nécessaires pour lancer un installateur. **Annuler la reprise** laisse en place les composants déjà installés.

L’installation automatique de `sqlsrv` et `pdo_sqlsrv` prend en charge PHP 7.4 et 8.0 à 8.6 en x64 Thread Safe. Si un pilote ODBC compatible est déjà présent, l’assistant le réutilise. Sinon, il affiche la licence d’ODBC 18 et installe le pilote après acceptation.

Le bouton **Activer la veille** programme une vérification à midi pendant ta session Windows. Chaque compte Windows active sa propre veille. La tâche utilise une copie dédiée dans `%LOCALAPPDATA%\WampAssistant\Watcher`. Tu peux déplacer l’EXE principal. Au lancement de l’assistant, une tâche existante est redirigée vers cette copie. Les installations demandent une confirmation.

## Mises à jour PHP automatiques sur un serveur

1. Dans l’assistant, ouvre **Règles automatiques PHP** et accorde les droits administrateur. Ce mode exige une installation WampServer locale dont les fichiers exécutables et la configuration sont contrôlés par les administrateurs et SYSTEM.
2. Coche **Auto** pour chaque branche à suivre, puis choisis si l’assistant doit configurer `cacert.pem` et installer `sqlsrv` et `pdo_sqlsrv`. Pour SQL Server, utilise d’abord le bouton SQL Server si aucun pilote ODBC compatible n’est installé.
3. Choisis le mode d’activation par branche. **Conserver la version active** installe le paquet en parallèle. **Si la branche est active** applique son nouveau correctif au PHP global. **Toujours activer** donne la priorité à une branche, même si une autre est actuellement active. Une seule branche peut avoir cette priorité.
4. Choisis une heure locale et enregistre. La tâche Windows s’exécute même sans session ouverte. Si Windows doit redémarrer, la tâche demande l’accord d’un administrateur connecté ou attend un redémarrage manuel. Une tâche de reprise reprend au démarrage sans session ouverte. Enregistre à nouveau les règles existantes pour ajouter la tâche de reprise. Les bascules peuvent interrompre Apache le temps de son redémarrage. Les réglages PHP propres aux VirtualHosts FastCGI se gèrent dans WampServer.

Consulte **Voir le journal** pour retrouver les mises à jour effectuées, les prérequis installés, les demandes de redémarrage et les erreurs. Pour désactiver le mode automatique, décoche toutes les branches et enregistre.

## Compilation locale

Sous Windows x64, exécute `./Build.ps1` dans PowerShell. Le script utilise le compilateur .NET Framework installé avec Windows et produit `WampAssistant.exe` dans ce dossier.
