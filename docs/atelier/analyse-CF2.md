# CFP, lot CF2 : Prépa (11/12/2026)

*Suite de l'[analyse CF0](analyse-cfp.md) et du [lot CF1](analyse-CF1.md).* Décision de Julien (11/12) : la reprise suit ce
que fait la tablette, sans `FEN_Prepa` ni `FEN_Prepa2` (ouvertes par aucun écran) ni les services que la tablette n'appelle pas.

## 1. Ce que fait la tablette

| Écran WinDev | Rôle | Service |
|---|---|---|
| `FEN_PreBL1` | Saisie du n° de pré-BL | `CFPpreBL` (paramètres `depot` et `depotPaye` envoyés, mais leur filtre est en commentaire dans le PHP) |
| `FEN_PreBL2` | Lignes du pré-BL : statut (« Cloturee »), article, réf. client, quantités attendue et préparée, palettes complètes et incomplètes, quantité du colis incomplet, désignation ; en-tête : date de départ, client | aucun (le code qui réagit au toucher d'une ligne est en commentaire) |

## 2. Reprise

| Point | Réalisation |
|---|---|
| Menu | Fonction 9 « Prépa » de la version CFP → `/atelier/produits-finis/cfp/prebl` (écran propre à la version, conception § 6.5) ; 10 et 11 restent en « bientôt » (lot CF3) |
| Écran | `Ecrans/Cfp/PagePrepaCfp.razor` : n° du pré-BL (même saisie que PPG), puis lignes en lecture ; ligne clôturée mise en évidence ; boutons « Autre pré-BL » et « Actualiser » |
| API | `GET /api/atelier/produits-finis/cfp/prebl/{n°}`, groupe réservé à la version CFP (`ExigerVersion("CFP")` : une session PPG ou GraphiDecor reçoit 403) |
| Service | `IExpeditionCfp` (Partage ; `IPrepaCfp` renommé au lot CF3), `Versions/Cfp/ExpeditionCfpService` : droit prépa ou expédition, comme le pré-BL de PPG |
| Données | `ProduitsFinisDb2.PreBlCfpAsync` (`ProduitsFinisDb2.ExpeditionCfp.cs`), requête de `CFPpreBL` : EXP510 (élément), EXP516 (ligne : lot, dépôt, quantité, `DCLOTU`), EXP509 (en-tête, `HENBL <> 'O'`), SPF010, AA0003 ; par ligne, unités prévues EXP517 / PROD_ENTITE |
| Règles | `Versions/Cfp/ReglesPrepaCfp` : palettes incomplètes = unités − complètes, au plus 1 ; colis incomplet = quantité préparée modulo le colisage de la ligne (`DEEMBPE`), à défaut celui de l'article (`DEMBP1`) ; clôturée si `DCLOTU = O` |

Écarts voulus avec le PHP :

- **Colisage nul** : le PHP divisait par zéro (avertissement PHP, valeur vide) ; le prototype affiche 0.
- **Ordre** : lignes clôturées d'abord, comme le PHP, puis par élément et n° de ligne (le PHP ne fixait pas l'ordre suivant).
- **Nombre de palettes de l'en-tête** : le WinDev l'écrasait par un compteur resté à 0 ; le prototype affiche `HNPALT`.

## 3. Tests

- `ReglesPrepaCfpTests` : palettes incomplètes, colis incomplet (colisage de la ligne, de l'article, aucun), clôture.
- `ParticularitesProduitsFinisTests` : la fonction 9 de CFP mène à son écran, 10 et 11 en « bientôt ».

À l'essai (société 20, quand elle sera en base) : un pré-BL non livré avec des lignes préparées en partie et une ligne
clôturée ; un pré-BL livré (refus « Pré-BL non trouvé ou déjà livré ») ; une session PPG qui appelle l'adresse de CFP (403).
