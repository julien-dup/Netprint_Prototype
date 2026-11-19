# Reste à faire — Portail et interface

_Points en attente de ce module : à décider, à développer ou à vérifier. On ajoute chaque nouveau point, on raye ce qui est fait. Les numéros de paragraphe (§ 1.8…) sont ceux de l'ancien document unique, cités dans le code._

Légende : 🔴 bloquant ou prioritaire · 🟠 important · ⚪ plus tard.


## 7. Portail et interface

| Prio | Sujet | Notes |
|---|---|---|
| ✅ | ~~Recherche du haut : liste des devis en erreur~~ | Avec « Devis types » comme filtre par défaut, la liste ouverte sur un client affiche « Le client ne doit pas être renseigné pour les devis types » (Portail-b). Corrigé le 11/11 (branche `ventes/tests-ecrans-devis`) : la liste d'un client ignore ce filtre |
| ⚪ | Recherche du haut : limites | Pas de recherche par n° de client (compte auxiliaire) ; prospects non cherchés ; « 68916/9 » cherche le n° 68916 sans filtrer la clé (Portail-b) |
| ⚪ | Design : reste de la passe « unslop » | Émojis des actions de la fenêtre de saisie du devis (`FenetreSaisie.razor`), graisses 700 dans les grilles métier, icône « Gestion des outils plats » du serveur de recette (`appsettings.Production.json`) ; fond en dégradé bleu gardé par décision |
