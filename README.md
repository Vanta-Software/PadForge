# PadForge

> **TEST-VERSION BUGS ARE POSSIBLE**

Remappage libre et gratuit des périphériques de jeu sous Windows 11 x64 :

- **n'importe quelle manette → clavier et souris** (ex. bouton A / Croix → touche E) : Xbox et XInput,
  PlayStation (DualShock 3/4, DualSense), Nintendo (Switch Pro, Joy-Con) et manettes génériques, en USB ou Bluetooth.
  Chaque profil lit toutes les manettes ou une manette précise ;
- **clavier et souris → manette virtuelle au choix** par profil : **Xbox 360** (XInput), **DualShock 4**
  (PlayStation 4), **Xbox One S, Xbox Series X|S, Xbox Elite 2, DualSense, DualSense Edge, DualShock 3** ou
  **Nintendo Switch Pro**, avec la souris sur un stick ;
- **manette → manette** : la manette physique pilote la manette virtuelle (ex. DualSense vue comme une Xbox 360),
  sticks et gâchettes en analogique, avec remappage bouton par bouton ;
- **volant** (Logitech G920, G29…) vu comme une manette : braquage → stick gauche, pédales → gâchettes, angle de braquage réglable et calibrage ;
- **vibrations** : celles demandées par le jeu à la manette virtuelle sont renvoyées vers la vraie manette ;
- **Shift** : un bouton maintenu donne accès à une deuxième couche de liaisons (une entrée absente garde sa liaison normale) ;
- **macros** : une entrée joue une suite de touches, clics ou boutons, avec durée, pause et appuis combinés ;
- **macros clavier** : un onglet à part, où une touche ou un clic joue une suite de touches, sans manette ;
- **turbo** : une entrée maintenue répète sa sortie, de 5 à 20 fois par seconde ;
- **molette** : une entrée fait un cran vers le haut ou le bas (avec le turbo, elle défile tant qu'on la tient) ;
- **visée au gyroscope** (DualSense, DualShock 4, Switch Pro) : la manette bouge la souris, en maintenant une gâchette ou en permanence ;
- **profil à la manette** : Back / Create / − maintenu puis croix gauche ou droite ;
- **barre de profil** : quand la manette ou un jeu change de profil, son nom s'affiche 2 s en haut à gauche (pas sur un jeu en plein écran exclusif) ;
- **enregistrement de macro** : jouez la suite de touches, clics ou boutons, puis Échap ;
- **couleur** : barre lumineuse DualSense / DualShock 4 par profil ;
- **zones mortes** : une par stick et par profil, contre un stick qui bouge tout seul ;
- **batterie** : niveau de la manette sans fil, et notification quand elle est faible ;
- **gâchettes adaptatives** (DualSense) : avec la manette virtuelle DualSense, les effets demandés par le jeu sont
  transmis à la vraie manette ; sinon les gâchettes suivent les vibrations. Résistance fixe ou détente d'arme au choix, par profil ;
- **aperçus** : la manette réelle (teinte selon l'édition de la DualSense) et la virtuelle, dans les onglets à manettes ;
- interface « verre fumé » avec un fond d'écran au choix : rubans, boucle, circuit ou néon en quatre couleurs, qui ondulent à 60 images par seconde (réglable ou désactivable), ou votre propre image, fixe.
- **mode « Jeux »** : un profil s'active tout seul quand un jeu se lance (ex. GTA V avec une manette PS5) ;
- **sauvegarde** de tous les profils en un fichier, restauré par « Importer » (la liste des jeux et les réglages n'y sont pas) ;
- profils locaux en JSON, raccourci global de suspension, blocage optionnel des entrées remappées.

Licence MIT. Pas de compte, pas de publicité, pas d'abonnement, aucune fonction payante.

## Composant de manette virtuelle

| | |
|---|---|
| Composant | **ViGEmBus 1.22.0** (Nefarius Software Solutions e.U.) |
| Licence | BSD-3-Clause : redistribution libre, y compris du binaire |
| Signature | Installateur Authenticode valide (DigiCert). Pilote signé pour Windows 10/11 x64 |
| Maintenance | **Archivé depuis novembre 2023** : il fonctionne, mais il ne recevra plus de correctifs |
| Installation | Droits administrateur requis. En général pas de redémarrage. Compatible Secure Boot |
| Client .NET | Nefarius.ViGEm.Client 1.21.256 (MIT, NuGet) |

Aucune alternative gratuite, signée et encore maintenue n'offre aujourd'hui une manette XInput virtuelle.
L'architecture isole donc le pilote derrière l'interface `IVirtualPad`, pour pouvoir le remplacer sans toucher au moteur.

### Les autres manettes virtuelles (HIDMaestro)

Xbox One S, Series X|S, Elite 2 (sans les palettes), DualSense, DualSense Edge, DualShock 3 (sans vibration) et
Switch Pro viennent de **HIDMaestro 2.4.2** (MIT). Elles ne changent rien tant qu'on n'en choisit pas une. Quand un
profil en utilise une :

- PadForge doit tourner **en administrateur** (bouton « Relancer en administrateur » dans le panneau de droite). Au
  démarrage avec Windows, PadForge n'est pas administrateur : la manette attend la relance ;
- au premier usage, le pilote et un certificat « HIDMaestroTestCert » sont installés. Le certificat est créé sur le
  PC, propre à ce PC, pour la signature de code, et ajouté aux autorités de confiance de Windows ;
- désinstaller PadForge ne les retire pas. Pour le faire, lancer en administrateur `HIDMaestroUninstall.exe`, fourni
  dans l'archive des [versions de HIDMaestro](https://github.com/hifihedgehog/HIDMaestro/releases) (il retire
  HIDMaestro pour tous les programmes qui l'utilisent) ;
- des anti-triches détectent les manettes virtuelles.

## Mode « Jeux »

Certains jeux, comme GTA V Legacy (`GTA5.exe`), attendent une manette Xbox. Le bouton « Jeux » de la barre de titre sert à les déclarer :

1. Choisissez un programme ouvert, un fichier `.exe`, ou « Ajouter GTA V ». PadForge lui associe un profil manette → Xbox 360.
2. Quand le jeu se lance, son profil s'active, et une éventuelle suspension est levée. Quand il se ferme, le profil
   précédent revient, sauf si vous en avez choisi un autre entre-temps.

L'ajout du premier jeu active deux options, modifiables dans le même panneau : le démarrage avec Windows (valeur
`PadForge` de la clé `Run` de l'utilisateur, sans droits administrateur) et le maintien en arrière-plan (icône près de
l'horloge) quand on ferme la fenêtre. La détection lit seulement le nom des programmes en cours : PadForge n'ouvre
pas le jeu et n'y injecte rien.

### Masquer la vraie manette (facultatif)

| | |
|---|---|
| Composant | **HidHide 1.5.230** (Nefarius Software Solutions e.U.) |
| Licence | MIT |
| Signature | Installateur Authenticode valide (DigiCert) ; empreinte SHA-256 vérifiée par `build.ps1` |
| Installation | Jamais automatique : bouton « Installer HidHide… » du panneau « Jeux ». Droits administrateur et **redémarrage** requis |

Avec l'option « Masquer la vraie manette » d'un profil, les autres programmes ne peuvent plus ouvrir la manette lue par
ce profil. Elle redevient visible à la suspension, au changement de profil, à la fermeture, ou au démarrage suivant de
PadForge après un plantage (`hidden-pads.json` garde la trace de ce qui est masqué). Les réglages faits dans HidHide par
l'utilisateur sont conservés. Limites : sans effet sur les manettes Xbox / XInput ; un programme qui avait déjà ouvert la
manette la garde jusqu'à ce qu'on la débranche.

## Lecture des manettes physiques

| | |
|---|---|
| Manettes Xbox / XInput | API XInput de Windows (aucune dépendance) |
| Toutes les autres | **SDL 3.4.22** (`SDL3.dll`, build officiel win32-x64, licence zlib, SHA-256 vérifié) |
| Disposition | positionnelle : le bouton du bas est « A » sur Xbox, « Croix » sur PlayStation, « B » sur Switch |

Les manettes créées par ViGEmBus (celles de PadForge ou d'un autre outil) sont reconnues dans l'arbre des
périphériques Windows et ne sont jamais relues comme manettes physiques : pas de boucle. Une manette inconnue de SDL
est lue avec une disposition générique (axes 1-4 = sticks, boutons 1-4 = A B X Y…).

## Installation

### Avec l'installateur

1. Lancez `PadForge-1.0.0-setup-x64.exe`. Il demande les droits administrateur.
2. Laissez cochée l'option « Installer le pilote ViGEmBus ». L'assistant officiel de ViGEmBus s'ouvre ; acceptez sa licence.
3. Lancez PadForge depuis le menu Démarrer.

L'exécutable n'est pas signé : SmartScreen affichera « Windows a protégé votre ordinateur ». Cliquez sur
« Informations complémentaires », puis « Exécuter quand même ». Si **Smart App Control** est actif, Windows bloque
les exécutables non signés ; il faut alors signer l'application (voir « Suite »).

### Version portable

1. Décompressez `PadForge-1.0.0-portable-x64.zip`.
2. Installez le pilote : `redist\ViGEmBus_1.22.0_x64_x86_arm64.exe`, ou bouton « Installer ViGEmBus » dans l'application.
3. Lancez `PadForge.exe`. Les fonctions manette → clavier marchent même sans le pilote.

Les profils sont enregistrés dans `%APPDATA%\PadForge`. La variable d'environnement `PADFORGE_DATA_DIR` permet de choisir un autre dossier.

Lien permanent vers le dernier installateur (pour un site web) :
`https://github.com/Vanta-Software/PadForge/releases/latest/download/PadForge-setup-x64.exe`

## Mises à jour

PadForge consulte la page publique des versions du dépôt GitHub au démarrage, puis toutes les 6 heures. Il le fait
sans compte et n'envoie aucune donnée personnelle. On peut couper cette vérification dans Réglages → Mises à jour.

Quand une version plus récente existe, un bouton « Mise à jour x.y.z » apparaît dans la barre de titre. L'installation
se fait en quatre étapes :

1. PadForge télécharge l'installateur.
2. Il vérifie son empreinte SHA-256, publiée par GitHub ou à défaut dans `SHA256SUMS.txt`. Si elle ne correspond pas,
   la mise à jour est refusée.
3. Il lance l'installateur en mode silencieux, ce qui demande les droits administrateur.
4. L'installateur ferme PadForge, remplace les fichiers et le relance.

Les profils sont conservés. Une copie portable ouvre simplement la page de la nouvelle version.

Pour tester sans rien installer : `PadForge.SelfTest.exe --update`. Il télécharge le dernier installateur et vérifie son empreinte.

### Publier une version

1. Augmentez `<Version>` dans `Directory.Build.props`, enregistrez le changement dans git (commit) et envoyez-le sur GitHub (push).
2. Vérifiez que `gh auth status` montre le compte propriétaire du dépôt comme compte actif.
3. Lancez `powershell -ExecutionPolicy Bypass -File release.ps1 -Notes "Nouveautés…"`.

Le script compile, puis crée la version `vX.Y.Z` sur GitHub avec quatre fichiers : l'installateur, sa copie au nom fixe,
la version portable et `SHA256SUMS.txt`.

## Compiler

Prérequis : SDK .NET 10 et runtime .NET 8 (pour les tests). Inno Setup 6 est facultatif ; il sert uniquement à produire l'installateur.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Le script lance les tests unitaires, publie une version autonome (aucun runtime .NET requis sur le PC cible),
vérifie la signature de ViGEmBus, puis produit `artifacts\PadForge-<version>-portable-x64.zip` et, si
Inno Setup est présent, `artifacts\PadForge-<version>-setup-x64.exe`. La version vient de `Directory.Build.props`.

Pour lancer seulement les tests : `dotnet test`.

## Architecture

```
src/PadForge.Core      (net8.0, sans dépendance Windows)
  Model/               profils, liaisons, état de manette
  Engine/              RemapEngine (logique pure, testée), MouseStickProcessor, GameModeTracker
  Hiding/              PadHider : masque puis restaure, avec journal de reprise
  Storage/             JSON, profils par défaut
src/PadForge.Windows   adaptateurs de périphériques
  InputHookThread      hooks bas niveau clavier/souris + Raw Input (mouvement souris)
  XInputReader         lecture des manettes Xbox / XInput
  SdlPadReader         lecture des autres manettes via SDL 3 (PlayStation, Switch, génériques)
  DeviceTree           reconnaissance des manettes virtuelles ViGEmBus
  SendInputInjector    émission clavier/souris (codes de balayage)
  ViGEmVirtualPad      manette virtuelle Xbox 360 ou DualShock 4
  HidMaestroPad        les autres manettes virtuelles (HIDMaestro)
  RunningPrograms      programmes en cours (mode « Jeux »)
  HidHideDevice        commandes du pilote HidHide ; PadHidingService les applique hors de la boucle
  RemapHost            boucle ~1 kHz (réveillée à chaque touche ou clic), cycle de vie, retour au neutre
  PrecisionTimer       minuterie précise même quand la fenêtre est réduite
src/PadForge.App       interface WPF (MVVM)
tests/PadForge.Core.Tests   tests xUnit du moteur et du stockage
tools/PadForge.SelfTest     autotest des adaptateurs sur la machine réelle
```

**Pourquoi C#, .NET et WPF :** accès natif direct à XInput, SendInput, aux hooks et à Raw Input ; client ViGEm
officiel en .NET ; un seul langage pour l'interface et le moteur ; version LTS. Le moteur ne dépend pas de Windows :
il est testé sans matériel.

**Garanties de retour au neutre :** au changement de profil, à la suspension (bouton ou raccourci), à la
déconnexion d'une manette physique et à la fermeture, le moteur relâche chaque touche et chaque bouton émulés,
puis centre les sticks et les gâchettes avant de débrancher la manette virtuelle.

## Ce que voit le jeu

- **Clavier et souris → manette** : sans blocage, le jeu reçoit les entrées physiques **et** la manette virtuelle.
  Les options de blocage du profil masquent les touches et clics remappés, ou figent le curseur, grâce aux hooks bas
  niveau : ces entrées n'atteignent alors plus aucune application, y compris en Raw Input.
- **Manette → clavier** et **manette → manette** : la manette physique reste visible. Le jeu voit donc la manette
  physique et la manette virtuelle, sauf avec l'option « Masquer la vraie manette » (pilote facultatif HidHide).
- Pour un jeu lancé **en administrateur**, PadForge doit aussi être lancé en administrateur (isolation UIPI de Windows).
- Certains anti-triches refusent les entrées injectées ou les manettes virtuelles.

## Vérifications à faire sur le PC

1. Lancer l'installateur ou ViGEmBus, puis `PadForge.SelfTest.exe` : tous les tests doivent être « OK ».
2. Profil « Manette → clavier et souris » : dans le Bloc-notes, le bouton A (ou Croix sur une manette PlayStation) tape « e ».
   Dans le panneau de droite, choisir une manette précise, puis vérifier que les autres sont ignorées.
   « Ajouter une liaison » → « Stick de la manette → déplacement souris » : le stick choisi déplace le curseur
   (vitesse, zone morte, précision et inversion verticale réglables sous le tableau).
   Onglet « Manette → Manette », case « Recopiées telles quelles » : dans un testeur XInput, la manette virtuelle reproduit
   la manette physique, et un bouton remappé (ex. A → B) suit sa nouvelle sortie.
3. Profil ZQSD ou WASD : dans un testeur XInput, les touches pilotent le stick gauche, la souris le
   stick droit, et le clic gauche la gâchette RT.
4. Choisir « DualShock 4 » dans le panneau de droite : dans un testeur de manette HID (ou un jeu ou un émulateur
   PlayStation), le clic gauche pilote R2.
5. Relâcher les touches, arrêter la souris, puis appuyer sur F8 (modifiable dans Réglages) : la manette virtuelle revient au neutre.
6. Fermer et relancer PadForge : les profils et le profil actif sont conservés.
7. Panneau « Jeux » : ajouter un jeu, fermer la fenêtre, lancer le jeu. Une manette Xbox 360 apparaît, puis disparaît avec le jeu.
8. Si « Intégrité de la mémoire » (HVCI) est active : vérifier que ViGEmBus se charge (statut « connectée » dans le tableau de bord).

## Suite (après la V1)

- Gyroscope et pavé tactile des manettes PlayStation.
- Courbes de réponse avancées : courbes par axe, zones mortes, accélération de la souris.
- Couches de commandes : appui long, double appui, enregistrement des macros en direct.
- Signature de code des binaires, pour Smart App Control et SmartScreen.
