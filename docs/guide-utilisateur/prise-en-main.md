# Prise en main

Ce qui suit vaut pour **tous les modules**.

## Se connecter

L'application s'ouvre dans le navigateur (Edge, Chrome), à l'adresse donnée par le service informatique. Rien n'est à
installer sur le poste.

| Zone | Quoi saisir |
| --- | --- |
| Profil | votre profil IBM i (le même que pour le 5250 et le WinDev) |
| Mot de passe | votre mot de passe IBM i |
| Société | le code société (par exemple `8`) |
| Compte général | facultatif ; 411000 par défaut |

**Rester connecté** garde la session 30 jours sur ce poste. Sinon, elle se ferme à la fermeture du navigateur, ou après
10 heures sans activité.

Si vous ouvrez un lien vers un écran sans être connecté, l'application demande la connexion puis vous ramène sur cet
écran.

## L'écran

```
┌────────────────────────────────────────────────────────────────────────────┐
│ NetPrint  Devis  8 · SOCIÉTÉ     [ Recherche : n°, client ou module ]  ? DUPONT ▾ │  barre d'application
├──────────┬─────────────────────────────────────────────────────────────────┤
│ Accueil  │                                                                 │
│ Modules  │                 l'écran du module                               │
│ ouverts  │                                                                 │
└──────────┴─────────────────────────────────────────────────────────────────┘
```

- **La barre d'application** (en haut) : le module en cours, la société, la recherche, l'aide clavier (**?**) et le
  menu utilisateur (votre profil).
- **Le bandeau de gauche** : l'Accueil, puis les **modules ouverts** pendant la session. Un clic sur un module vous
  ramène **là où vous l'aviez laissé**, avec vos critères et votre liste. La croix le retire du bandeau. Le bouton du
  haut replie le bandeau pour ne garder que les icônes.

## L'accueil

L'accueil présente les **domaines** (Ventes, Logistique, Facturation, Fabrication…). Un clic sur un domaine affiche ses
modules ; un clic sur un module l'ouvre. La dernière tuile, **Autres applications**, mène aux applications web
existantes (GestionOutils…).

## La recherche unique

La zone de recherche en haut de l'écran trouve une fiche sans passer par le module :

- **un numéro** (`12345`, `68916/9`) : il est cherché partout, devis, dossiers et commandes, BL, factures. S'il n'y a
  qu'une fiche, elle s'ouvre directement ; sinon, la liste des fiches de ce numéro s'affiche ;
- **un nom** : les clients dont le nom correspond, avec pour chacun des liens vers ses devis, ses commandes, ses BL…
- pendant la frappe, les **modules** dont le nom correspond sont proposés : flèches ↑ ↓ puis Entrée.

## Les listes

Toutes les listes fonctionnent de la même façon.

1. **Rien n'est chargé à l'ouverture.** Saisissez des critères, puis **Chargement** (ou Entrée dans un critère).
   Une recherche sans aucun critère demande confirmation, car elle peut être longue (dans les Devis, au moins un
   critère est obligatoire, comme dans le WinDev).
2. **Au plus 10 000 lignes.** Au-delà, la liste est coupée et un message demande d'affiner les critères.
3. **Trier** : le bouton ▲ / ▼ à droite du titre d'une colonne (croissant, décroissant, puis ordre d'origine).
4. **Filtrer** : un clic sur le titre de la colonne ouvre une bulle de filtre (contient, commence par, entre deux dates…).
   Un ⏷ bleu signale une colonne filtrée.
5. **Largeur** : tirer le bord droit d'un titre ; double-clic sur ce bord pour revenir à la largeur d'origine.
6. **Colonnes affichées** : bouton **▦ Colonnes**.
7. **Ouvrir une fiche** : double-clic sur la ligne. **Clic droit** : les actions possibles sur la ligne.

L'application **retient vos réglages** (colonnes, largeurs, tri, valeurs par défaut) pour votre profil et votre société,
quel que soit le poste.

## Saisir

- **F4** ou le bouton **…** à côté d'une zone ouvre la liste de choix (clients, papiers, opérations…). Tapez un ou
  plusieurs mots pour filtrer ; un mot terminé par `*` doit commencer la zone (`DUP*`).
- **Double-clic dans une zone date** : date du jour.
- Les messages d'erreur s'affichent dans une fenêtre, ou sous la zone concernée.
- Une icône **ⓘ** à côté d'un libellé donne la définition de la donnée et, parfois, comment elle est calculée.

## Raccourcis

| Touche ou geste | Effet |
| --- | --- |
| Entrée (dans les critères) | lancer la recherche |
| Double-clic sur une ligne | ouvrir le détail |
| Double-clic dans une zone date | date du jour |
| F4 ou bouton « … » | rechercher dans la liste de choix |
| Clic droit sur une ligne | actions de la ligne |
| ▲ / ▼ d'un titre de colonne | trier |
| Clic sur un titre de colonne | filtrer |

Le bouton **?** de la barre d'application les rappelle.

## Changer de société, se déconnecter

Menu utilisateur (votre profil, en haut à droite) :

- **Paramètres (société, comptes)** : changer de société, de compte général ou de compte client par défaut, sans
  ressaisir le mot de passe. Après un changement de société, l'application revient à l'accueil.
- **Se déconnecter**.

## Quand un écran a un problème

Si un écran affiche un cadre rouge **« Cet écran a rencontré une erreur »** :

1. notez le numéro **INC-…** affiché, ou cliquez sur **Copier le rapport** ;
2. envoyez-le au support avec ce que vous étiez en train de faire.

Votre session reste ouverte : vous pouvez ouvrir un autre écran ou réessayer. Seules les saisies non enregistrées de cet
écran sont perdues.

Si tout l'écran se fige avec le message « Une erreur inattendue a interrompu l'écran », cliquez sur **Recharger la page**.
