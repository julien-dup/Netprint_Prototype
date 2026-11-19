# Guide technique

Ce guide explique **comment le code du prototype fonctionne**. Il s'adresse à un développeur qui connaît bien
WinDev et NetPrint, mais qui débute en C# et en Blazor.

Il ne remplace pas la documentation existante. Les comptes rendus des lots et les fiches des programmes RPG et WinDev
disent **ce que** fait chaque écran (règles métier, écarts avec l'existant). Le guide dit **comment** c'est construit,
et renvoie vers eux quand il faut le détail métier.

## Comment le lire

1. **Fondations** : à lire une fois, dans l'ordre. Elles expliquent ce qui est commun à tous les modules.
2. **Portail** : l'application elle-même (démarrage, connexion, menu, accueil).
3. **Modules** : une partie par module, toutes construites sur le même modèle. Elles se lisent dans n'importe quel ordre,
   une fois les Fondations connues.

| Partie | Pages | Pour savoir… |
| --- | --- | --- |
| Fondations | [Vue d'ensemble](fondations/vue-ensemble.md) | comment la solution est découpée, et pourquoi |
| | [Le C# expliqué par WinDev](fondations/csharp-pour-windev.md) | les notions du langage utilisées dans le projet |
| | [Blazor : un écran](fondations/blazor.md) | ce qu'est un fichier `.razor`, comparé à une fenêtre WinDev |
| | [Fil rouge : une recherche de devis](fondations/fil-rouge-recherche-devis.md) | le chemin complet d'un clic jusqu'à DB2 |
| | [Le Socle](fondations/socle.md) | la session, l'accès DB2, les erreurs, les travaux de fond |
| | [Le Noyau et Web.Commun](fondations/noyau-web-commun.md) | les services métier partagés et les composants d'écran communs |
| | [Les tests](fondations/tests.md) | comment le code est vérifié automatiquement |
| Portail | [Le démarrage de l'application](portail/demarrage.md) | `Program.cs` ligne par ligne |
| | [Connexion et session](portail/connexion-session.md) | ce qui se passe quand on clique sur « Se connecter » |
| | [Menu, accueil et modules](portail/navigation-modules.md) | comment un module apparaît dans l'application, et comment en ajouter un |
| Modules | [Ventes](modules/ventes.md), [Production](modules/production.md), [Logistique](modules/logistique.md), [Facturation](modules/facturation.md) | en cours de rédaction ; en attendant, les analyses et fiches de chaque module |
| Commun | [Produire un PDF](../editions-pdf.md), [Déploiement en recette](../deploiement-recette.md), [Référentiels extraits](../reference/README.md) | l'exploitation |
| Annexe | [Lexique](lexique.md) | les mots techniques, en une ligne chacun |

## Conventions de ce guide

- Les extraits de code viennent du dépôt. Le chemin du fichier est indiqué au-dessus ; le lien ouvre le fichier sur GitHub.
  Les extraits sont parfois raccourcis (`// …`) : le fichier fait foi.
- Les encadrés **WinDev** donnent l'équivalent le plus proche. Quand l'analogie est trompeuse, l'encadré le dit.
- Les encadrés **Point d'arrêt** indiquent où poser un point d'arrêt dans Visual Studio pour voir le mécanisme en action.

!!! tip "WinDev"
    Exemple d'encadré : un composant `.razor` joue le rôle d'une **fenêtre** WinDev.

!!! example "Point d'arrêt"
    Exemple d'encadré : poser un point d'arrêt (F9) sur la ligne indiquée, lancer avec F5, puis faire l'action décrite.

## Faire vivre le guide

Comme le reste de `docs/`, le guide vit dans le dépôt. Quand une demande de fusion change un mécanisme décrit ici
(la session, l'accès DB2, le branchement d'un module…), elle met aussi la page à jour.
