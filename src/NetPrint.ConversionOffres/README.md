# NetPrint.ConversionOffres : offres de prix RTF → DOCX (lot O0)

Convertit les données de l'application WinDev **Offre** (RTF) au nouveau format **DOCX** du prototype
(`docs/analyse-offre.md`) :

| Source (RTF) | Cible (DOCX) |
|---|---|
| CANOFFRE : canevas par chapitre | OFR210 : un modèle .docx par chapitre (type de produit, catégorie, sous-catégorie, chapitre, langue, présentation) |
| OFFRE : entête, corps, prix, pied | OFR200 : une offre .docx par devis / version / langue ; chapitres repérés par les signets `Chapitre_Entete`, `Chapitre_Corps`, `Chapitre_Prix`, `Chapitre_Pied` |
| OFRTXT : textes types communs | OFR220 avec `OTPROF` à blanc |
| `TexteType\Offre\*.rtf` d'un poste | OFR220 avec `OTPROF` = profil de l'utilisateur habituel du poste |

La conversion est faite par **Word** (COM, invisible) : à lancer sur un poste Windows où Word est installé.
Les tables RTF d'origine ne sont pas modifiées. Relancer remplace ce que la conversion avait écrit ; une offre
générée ou déposée depuis l'application (OFORIG ≠ C) n'est jamais écrasée.

Créer d'abord les tables : `db/db2/20261113-1500_OFR_offres_docx.sql`.

## Lancer

La chaîne `ConnectionStrings:Db2` est déjà dans les user secrets (même UserSecretsId que NetPrint.Reprise).

```
cd C:\SAAS\NetPrint_Prototype\src\NetPrint.ConversionOffres

# 1. Essai : conversion seule, .docx dans C:\SAAS\_claude\offres-docx, rien n'est écrit dans Db2
dotnet run -- --societe=8 --essai=1 --sortie=C:\SAAS\_claude\offres-docx

# 2. Une seule offre pour commencer
dotnet run -- --societe=8 --quoi=offres --devis=15417 --sortie=C:\SAAS\_claude\offres-docx

# 3. Toute la société : modèles, offres et textes types communs
dotnet run -- --societe=8 --sortie=C:\SAAS\_claude\offres-docx

# 4. Textes types d'un poste (dossier TexteType\Offre à côté de Offre64.exe), pour son utilisateur habituel
dotnet run -- --dossier="\\POSTE12\c$\NetPrint\Offre\TexteType\Offre" --profil=DUPONT
```

Options : `--quoi=modeles,offres,textes` (par défaut les trois), `--devis=15417`, `--bibliotheque=NP11F`,
`--sortie=…` (copie des .docx pour contrôle), `--essai=1` (rien écrit dans Db2), `--oui=1` (pas de confirmation).

Le compte rendu affiche, pour chaque modèle ou offre, le nombre de mots-clés `<$…>` trouvés dans le texte : un modèle
doit en contenir, une offre convertie normalement plus aucun (ils ont été remplacés à sa création par Offre.exe).
