# WampAssistant

Assistant Windows x64 pour installer WampServer, maintenir PHP et Apache et configurer des extensions PHP et des outils de développement.

## Distribution

Le fichier `WampAssistant.exe` est disponible à la racine du dépôt et dans les [versions publiées](../../releases). L’application se lance seule sous Windows x64 avec .NET Framework. Une connexion Internet est nécessaire pour consulter le catalogue et télécharger les composants. Windows demande les droits administrateur pour lancer les installateurs qui en ont besoin.

## Utilisation

1. Télécharge `WampAssistant.exe` dans les [versions publiées](../../releases) et lance-le.
2. Vérifie le dossier détecté ou sélectionne une installation existante. Sur une machine sans WampServer, sélectionne le paquet d’installation complète.
3. Sélectionne le paquet à installer, ou choisis une version PHP puis ouvre **Compléments PHP**. Le bouton **Outils externes** est disponible dès le lancement.

Les paquets téléchargés sont vérifiés par SHA-256. Après avoir ajouté une version de PHP ou d’Apache, sélectionne-la dans le menu de WampServer si tu souhaites l’activer.

Avant d’installer WampServer ou un add-on, l’assistant contrôle les redistribuables Visual C++ x86 et x64. L’installation complète vérifie aussi VC++ 2010 SP1, 2012 Update 4 et 2013 Update 5. Il applique le minimum publié pour le paquet ou la version v14 proposée dans le catalogue WampServer. Les runtimes manquants sont téléchargés depuis ce catalogue et vérifiés par SHA-256 avant installation.

Si un installateur demande un redémarrage, l’assistant enregistre la reprise puis demande ton accord. Tu peux choisir de redémarrer plus tard. Une installation lancée depuis l’interface reprend à la prochaine ouverture de session après un redémarrage. Windows peut redemander les droits nécessaires pour lancer un installateur. **Annuler la reprise** laisse en place les composants déjà installés.

L’installation automatique de `sqlsrv` et `pdo_sqlsrv` prend en charge PHP 7.4 et 8.0 à 8.6 en x64 Thread Safe. Si un pilote ODBC compatible est déjà présent, l’assistant le réutilise. Sinon, il affiche la licence d’ODBC 18 et installe le pilote après acceptation.

## Compléments PHP

Sélectionne une version de PHP et ouvre **Compléments PHP**. La recherche et les filtres conservent les cases déjà cochées. Le tableau indique ce que PHP charge avec `php.ini` et `phpForApache.ini`. Coche les extensions, applique la sélection, puis recharge Apache si nécessaire. L’assistant sauvegarde les fichiers remplacés et annule les modifications si le test échoue.

- **Extensions fournies**. Active notamment `intl`, `gd`, `zip`, `openssl`, `ldap` et les pilotes PostgreSQL si leurs DLL sont présentes.
- **Xdebug, Imagick, Redis, APCu, MongoDB et ionCube Loader**. Les paquets officiels vérifiés ciblent PHP 8.2 et 8.3 x64 Thread Safe. Le complément Redis fournit le client PHP. MongoDB requiert un serveur MongoDB existant pour les connexions. ionCube est chargé avant OPcache et Xdebug.
- **Oracle OCI8 et PDO_OCI**. OCI8 est disponible en PHP 8.2 et 8.3 x64 Thread Safe. PDO_OCI utilise la DLL fournie avec les distributions PHP 8.3 compatibles. L’assistant prépare le client Oracle 19.33 après acceptation des conditions et vérifie le runtime Visual C++ v14 x64. Applique Oracle depuis **Compléments PHP** pour chaque version PHP souhaitée. Après un changement de version d’Apache, applique de nouveau les compléments Oracle et Imagick utilisés pour installer leurs bibliothèques dans le dossier `bin` d’Apache actif.
- **Composer**. Le fichier `composer.phar` est installé dans le sous-dossier `wamp-assistant` du PHP sélectionné. **Vérifier un projet Composer** lit son `composer.lock` et indique les extensions requises.
- **Certificats et SQL Server**. Les actions **Configurer cacert.pem** et **Pilotes SQL Server** restent accessibles dans cet écran.

Pour retrouver les mêmes compléments après un nouveau correctif PHP, sélectionne la branche dans **Règles automatiques PHP**, active sa mise à jour et coche les compléments. L’assistant configure et teste la nouvelle version avant l’activation d’Apache.

Le bouton **Activer la veille** programme une vérification à midi pendant ta session Windows. L’alerte affiche les branches PHP et les versions disponibles. **Plus tard** reporte l’alerte. **Ignorer ces versions** la masque jusqu’à ce que la liste des paquets change. Chaque compte Windows active sa propre veille. La tâche utilise une copie dédiée dans `%LOCALAPPDATA%\WampAssistant\Watcher`. Tu peux déplacer l’EXE principal. Au lancement de l’assistant, une tâche existante est redirigée vers cette copie. Les installations demandent une confirmation.

## Outils externes

- **Mailpit**. Installe et démarre la boîte de réception de test. Configure tes projets pour envoyer leurs messages à `127.0.0.1:1025`, puis ouvre la boîte de réception sur `http://127.0.0.1:8025`. Les messages sont conservés dans le profil Windows.
- **Redis / Memurai**. L’assistant peut télécharger et ouvrir l’installateur de Memurai Developer pour le développement local. Dans le dossier d’installation par défaut, l’assistant peut ensuite le démarrer sur `127.0.0.1:6379`. Le test Redis fonctionne aussi avec un serveur existant ou une instance WSL joignable. Il accepte TLS et utilise les certificats de confiance Windows. Les processus Mailpit et Memurai démarrés depuis l’assistant s’arrêtent à sa fermeture.
- **Oracle Instant Client**. Télécharge et vérifie le paquet Basic x64 pour préparer l’activation d’OCI8 et de PDO_OCI dans **Compléments PHP**.

## Mises à jour PHP automatiques

1. Ouvre **Règles automatiques PHP**. Le **Mode PC Windows** fonctionne avec une installation WampServer standard. La recherche se lance à l’ouverture de session et à l’heure choisie si la session est ouverte. Lorsqu’une mise à jour est disponible, Windows demande une fois les droits administrateur pour les installations et les activations de ce passage.
2. Sélectionne une branche à gauche et coche **Installer automatiquement les mises à jour**. Dans le même panneau, choisis ses compléments et les options `cacert.pem` et SQL Server. Pour SQL Server, utilise d’abord **Pilotes SQL Server** si aucun pilote ODBC compatible n’est installé.
3. Choisis le mode d’activation par branche. **Conserver la version active** installe le paquet en parallèle. **Si la branche est active** applique son nouveau correctif au PHP global. **Toujours activer** donne la priorité à une branche, même si une autre est actuellement active. Une seule branche peut avoir cette priorité.
4. Choisis une heure locale et enregistre. La fenêtre se ferme après un enregistrement réussi. Si Windows doit redémarrer, l’assistant demande ton accord. En mode PC, la tâche reprend à l’ouverture de session et Windows peut redemander les droits administrateur. Les bascules peuvent interrompre Apache le temps de son redémarrage. Les réglages PHP propres aux VirtualHosts FastCGI se gèrent dans WampServer.

Le lien **Mode sans session** ouvre la configuration facultative d’une tâche machine. Ce mode fonctionne aussi sur un PC, avec une installation locale dont les exécutables et la configuration sont protégés par les administrateurs et SYSTEM. Après sa configuration initiale, il installe et reprend au démarrage sans session ouverte. Un redémarrage Windows exige toujours l’accord d’un administrateur connecté ou un redémarrage manuel.

Consulte **Voir le journal** pour retrouver les mises à jour effectuées, les prérequis installés, les demandes de redémarrage et les erreurs. Pour désactiver le mode automatique, décoche toutes les branches et enregistre.

## Compilation locale

Sous Windows x64, exécute `./Build.ps1` dans PowerShell. Le script utilise le compilateur .NET Framework installé avec Windows et produit `WampAssistant.exe` dans ce dossier.
