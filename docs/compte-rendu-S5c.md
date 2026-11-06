# Lot S5c — écarts mineurs de la saisie des devis (06/11/2026)

Branche : `ventes/saisie-devis-s5c`. Décisions de Julien : représentant du profil **imposé** ; enseigne **à blanc,
saisissable** ; recherche F4 complète des articles (SPF010R) **reportée**.

## Ce qui est fait
- **Contrôles 799 / 1727 / 1726** (SPCTR4 14013–14030) : pages nulles, fond perdu différent de O / N, dépassant
  différent de blanc / D / G. `ImpositionDevis.ControlerZonesElement`, appelé à chaque contrôle d'un élément
  (`ErreurImpression`, éléments 1 à 30), avant l'imposition : bloquant comme les autres erreurs d'élément.
- **SPMACH, roto fixe** (MTTYPE 2) : la largeur maxi d'impression (MTLRFT) n'est prise par défaut que hors produit
  continu (RTYPD ≠ 2), comme DEV100 (`ImpressionDevis.ControlerFormats`).
- **Textes libres et frais annexes dans l'empreinte** (contrôle optimiste) : D50004 (texte du devis), D60004 (textes
  des éléments), D50005 (frais, par version). Une modification concurrente de ces tables fait refuser l'enregistrement
  au lieu d'être écrasée.
- **Chemin de façonnage à la création** (écran 0, EECHEF → DECHEF) : zone et recherche (`ListeChoix.CheminFaconnage`,
  DEV066E) dans « ＋ Nouveau devis » (devis vierge ou modèle), contrôle 78 (SPCAT), écrit dans D5000F à
  l'enregistrement ; il sert aux rubriques par défaut (TBCHEM). Copie : celui du devis d'origine. Toujours non
  modifiable ensuite (écran 0 protégé, *IN93).
- **Enseigne** (*IN49, AA0007.SOP03 = O) : E2ENS est stockée dans **DEOPT4** (DS FENT5 / EENT5 de DEV100 : E2ENS ↔
  DEOPT4, E1ENRO ↔ DEOPT3, EECHEF ↔ DECHEF). Zone « Enseigne » (liste PRT320F, « Aucune ») dans le bloc Client de
  l'en-tête, seulement si la société est gérée par enseigne ; contrôle 1450 si renseignée ; à blanc à la création
  (PENSEI non transmis), reprise en copie. `EtatEntete.Enseigne`, `ReferentielEntete.Enseignes`, UPDATE DEOPT4.
- **Représentant imposé** (B000F.ILIMIT = O pour le profil) : en création, copie et renouvellement, le représentant du
  profil remplace celui de la fiche client, avec son taux ITXCOM ; la liste n'offre que lui ; contrôle bloquant si le
  représentant du devis est un autre (DEV100 ne contrôle rien : choix prototype, la consultation ne montrerait pas le
  devis). `SessionSaisieDevis.RepresentantImpose`, `EnteteDevis.DefautsCopie` / `Controler` (paramètre facultatif).
- Tests : `CreationDevisS5cTests.cs`.

## Écarts / limites
- Les contrôles 799 / 1727 / 1726 s'appliquent aussi aux devis existants : un ancien élément avec fond perdu à blanc
  bloque l'enregistrement tant qu'il n'est pas corrigé (comme DEV100 au passage sur l'écran 4).
- E9IDEM ≤ 0 → 1 (14009) non porté (éléments identiques saisis ailleurs).
- Enseigne supprimée (ENTAG = '*') : refusée (DEV100 la lit sans regarder l'étiquette).
- SPF010R : toujours code / désignation seulement.

## Essais à faire (Julien)
1. `dotnet build`, `dotnet test`.
2. Élément : pages à 0 → 799 ; fond perdu / dépassant (listes) → pas d'erreur.
3. Nouveau devis avec chemin de façonnage connu / inconnu (78) ; rouvrir : DECHEF renseigné.
4. Société gérée par enseigne : zone Enseigne, enregistrement, relecture (DEOPT4).
5. Profil limité à un représentant : création pour un client d'un autre représentant → représentant du profil.
6. Deux sessions sur le même devis, l'une modifie le texte libre et enregistre : l'autre est refusée à l'enregistrement.
