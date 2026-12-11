# StocksArticles PETREL, lot PET3 : clôture de l'OPR (11/12/2026)

*Suite du [lot PET2](analyse-PET2.md) ; écart relevé dans l'[analyse PET0](analyse-petrel.md) § 2 et § 3 (`PETclotureOPR`).*
Avec ce lot, StocksArticles PETREL a tout ce que fait son WinDev.

## 1. Ce qui est fait

Dans « Conditionner », un bouton **« Clôturer l'OPR »** sous la liste des cartons (bouton de `FEN_ConditionnementUnites2` de
PETREL), avec une confirmation dans l'écran. Le serveur refait les contrôles du PHP, dans son ordre :

| Contrôle | Refus |
|---|---|
| Un carton de l'OPR est ouvert (`PROD_COLISAGE.CLOTURE <> 'O'`) | « Clôture impossible : il reste n carton(s) ouvert(s). » |
| Une unité de l'OPR n'est dans aucun carton ou n'est pas au statut 4 (`PROD_ENTITE`) | « … n unité(s) non conditionnée(s). » |
| Une ligne d'article stocké n'est pas entièrement préparée (`OPR015.ODQTEA > ODQPREP`, `SPF010.ASTK = 'O'`) | « … n ligne(s) à préparer. » |

Si tout passe, un **courriel** part aux assistantes des commandes de l'OPR : adresse `AI00F.ACMELE` du profil qui a créé
l'OPR (`OPR010.OEPROF`), objet « Clôture OPR n », texte : opérateur, client, une ligne par commande et article (désignation,
quantité préparée, unité de vente). Puis l'écran revient à la saisie de l'OPR, comme le WinDev qui se referme.

**Rien n'est écrit en base**, comme dans le PHP : la clôture est un contrôle suivi d'un courriel. Un courriel qui ne part pas
(messagerie non paramétrée, adresse absente, serveur qui refuse) n'annule donc rien : l'opérateur voit l'OPR clôturé et un
avertissement.

## 2. Messagerie

Le courriel part par la messagerie de NetPrint (`IMessagerie` du Noyau, comme les envois de factures et d'ARC) :
- serveur, port et expéditeur de la **société 31 dans FAC010** (`PSMTPS`, `PSMTPP`, `PEXPEN`…). Le `custom.ini` de PETREL
  (section `[smtp]`) donne le serveur `groupetourneville-fr01e.mail.protection.outlook.com`, port 25, sans compte, expéditeur
  `contact@petrel-security.com` : à vérifier dans FAC010 de la société 31 ;
- garde-fou `Messagerie:Mode` de la configuration : en recette, `Desactive` (rien ne part, avertissement à la tablette) ou
  `Redirection` (tout part vers l'adresse de test).

Le PHP envoyait un courriel par assistante, en HTML ; le prototype en envoie un seul, en texte, à toutes les adresses
(différentes) des commandes de l'OPR.

**Journal des envois** (ajout du 11/12, demande de Julien) : chaque courriel parti ou refusé par le serveur est tracé dans
ENV100, type `OPR`, n° d'OPR dans `ENNDOC`, sans PDF, profil = login de la tablette (coupé à 10 caractères), statut envoyé,
test (redirection) ou échec. Comme pour l'ARC, une messagerie indisponible ne tente rien et ne trace rien ; une trace qui
échoue ne fait pas échouer la clôture (journal technique). Le journal des envois (Noyau) acceptait déjà un envoi sans PDF
(`ENPDF` à NULL).

## 3. Comment

Troisième particularité de la version (`IParticularitesStocks.ClotureOpr`), à oui pour PETREL seulement ; le serveur le dit à
l'écran (`ConditionnementOpr.ClotureOpr`). StocksArticles (PRINTOR) n'a pas le bouton, et l'API refuse la clôture pour sa
version. API : `POST /opr/cloture` (`ClotureOpr`).

## 4. Tests

- `ReglesClotureOprTests` : refus dans l'ordre du PHP, texte et objet du courriel, adresses non vides et uniques.
- `ParticularitesStocksTests` : `ClotureOpr` à oui pour PETREL seulement.

## 5. Bilan de StocksArticles PETREL

Lots PET0 à PET3 (10-11/12/2026) : version `PET` de la famille Stocks articles, avec ses 13 fonctions. Les écarts avec
StocksArticles sont des particularités de la version (`Versions/Pet/ParticularitesPet.cs`) : 160 unités par opération,
réédition `DOS155NAV`, lecture de l'OPR (ordre, commentaires), cartons typés (type, palette, poids proposé, hauteur), étiquette
de contenu (référence client, unité de vente), clôture de l'OPR. Rien en base à créer ; paramètres de la société 31 :
[PET1 § 2](analyse-PET1.md).
