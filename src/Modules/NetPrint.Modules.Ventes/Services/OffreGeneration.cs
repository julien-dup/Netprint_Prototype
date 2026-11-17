using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Offres de prix, lot O2 : génération du .docx d'une offre depuis les modèles (un .docx par chapitre), sans base ni
// Word. Reprise d'Offre.exe (CreationOffre, DecodeOffre, DecodeDetail, DecodePrixHorizontal / Vertical, DecodeFrais) :
//   1. assemblage : entête, corps, prix, pied à la suite, chacun repéré par un signet « Chapitre_… » (comme les
//      offres converties) ; un chapitre sans modèle laisse une ligne vide ;
//   2. blocs répétés : <DETAIL>…<\DETAIL> une fois par élément, <DETAILPRIX>…<\DETAILPRIX> une fois par hypothèse
//      (présentation horizontale : une ligne par hypothèse ; verticale : une colonne par hypothèse, séparées par une
//      tabulation), <DETAILFRAIS>…<\DETAILFRAIS> une fois par frais annexe ; un bloc sans donnée est retiré ;
//   3. <US>…<\US> dans une ligne de prix : retiré avec son contenu quand le prix à l'unité suivante est nul ;
//   4. mots-clés <$XXXX> : dans un bloc, la valeur de la ligne ; ailleurs, la valeur du devis (un mot-clé d'élément
//      hors bloc prend le premier élément). Un mot-clé inconnu reste tel quel, comme dans Offre.exe.
// Word coupe parfois une balise en plusieurs morceaux de texte : elles sont recollées avant tout.
// =====================================================================
internal static class OffreGeneration
{
    public static readonly (string Code, string Signet)[] Chapitres =
    [
        ("E", "Chapitre_Entete"), ("C", "Chapitre_Corps"), ("P", "Chapitre_Prix"), ("I", "Chapitre_Pied"),
    ];

    private static readonly Regex Structure = new(@"<\\?(?:DETAILPRIX|DETAILFRAIS|DETAIL|US)>", RegexOptions.Compiled);
    private static readonly Regex MotCle = new(@"<\$[A-Z0-9]+>", RegexOptions.Compiled);
    private static readonly Regex Balise = new(@"<\\?(?:DETAILPRIX|DETAILFRAIS|DETAIL|US)>|<\$[A-Z0-9]+>", RegexOptions.Compiled);

    public static byte[] Generer(IReadOnlyDictionary<string, byte[]> modeles, ContenuOffre contenu)
    {
        using var flux = new MemoryStream();
        flux.Write(Assembler(modeles));
        using (var doc = WordprocessingDocument.Open(flux, true))
        {
            Remplir(doc.MainDocumentPart!.Document.Body!, contenu);
            doc.MainDocumentPart.Document.Save();
        }
        return flux.ToArray();
    }

    // ---------- 1. Assemblage des chapitres dans le premier modèle présent (styles et mise en page de celui-ci) ----------
    internal static byte[] Assembler(IReadOnlyDictionary<string, byte[]> modeles)
    {
        var premier = Chapitres.Select(c => c.Code).FirstOrDefault(modeles.ContainsKey)
            ?? throw new InvalidOperationException("Aucun modèle d'offre pour ce devis (type de produit, catégorie, sous-catégorie, langue).");
        using var flux = new MemoryStream();
        flux.Write(modeles[premier]);
        using (var doc = WordprocessingDocument.Open(flux, true))
        {
            var corps = doc.MainDocumentPart?.Document.Body ?? throw new InvalidOperationException("Modèle d'offre sans contenu.");
            var section = corps.Elements<SectionProperties>().LastOrDefault();
            var blocs = new List<(string Signet, List<OpenXmlElement> Elements)>();
            foreach (var (code, signet) in Chapitres)
            {
                List<OpenXmlElement> elements;
                if (!modeles.TryGetValue(code, out var fichier)) elements = [new Paragraph()];
                else if (code == premier) elements = corps.ChildElements.Where(e => e is not SectionProperties).ToList();
                else
                {
                    using var source = new MemoryStream(fichier);
                    using var autre = WordprocessingDocument.Open(source, false);
                    elements = autre.MainDocumentPart?.Document.Body?.ChildElements
                        .Where(e => e is not SectionProperties).Select(e => e.CloneNode(true)).ToList() ?? [new Paragraph()];
                    // Une rupture de section du chapitre renverrait à des en-têtes absents du document assemblé
                    foreach (var rupture in elements.SelectMany(e => e.Descendants<SectionProperties>()).ToList()) rupture.Remove();
                }
                blocs.Add((signet, elements));
            }
            corps.RemoveAllChildren();
            var numero = 9100;
            foreach (var (signet, elements) in blocs)
            {
                corps.Append(new BookmarkStart { Id = numero.ToString(), Name = signet });
                foreach (var e in elements) corps.Append(e);
                corps.Append(new BookmarkEnd { Id = numero.ToString() });
                numero++;
            }
            if (section is not null) corps.Append(section);
            // Identifiants de paragraphe : ils seraient en double (chapitres de fichiers différents, blocs recopiés)
            foreach (var p in corps.Descendants<Paragraph>())
            {
                p.ParagraphId = null;
                p.TextId = null;
            }
            doc.MainDocumentPart!.Document.Save();
        }
        return flux.ToArray();
    }

    // ---------- Copie « Corps » : le chapitre d'une autre offre remplace celui de l'offre générée ----------
    public static byte[] RemplacerChapitre(byte[] offre, byte[] source, string signet)
    {
        List<OpenXmlElement> elements;
        using (var fluxSource = new MemoryStream(source))
        using (var docSource = WordprocessingDocument.Open(fluxSource, false))
        {
            var corpsSource = docSource.MainDocumentPart?.Document.Body ?? throw new InvalidOperationException("L'offre à copier est vide.");
            elements = ElementsDuChapitre(corpsSource, signet)?.Select(e => e.CloneNode(true)).ToList()
                ?? throw new InvalidOperationException("Le corps de l'offre à copier n'est pas repéré (signet absent) : copier la globalité.");
        }
        // Les signets, ruptures de section et identifiants de l'autre offre ne suivent pas
        foreach (var e in elements.SelectMany(x => new[] { x }.Concat(x.Descendants())).ToList())
        {
            if (e is BookmarkStart or BookmarkEnd or SectionProperties) e.Remove();
            else if (e is Paragraph p)
            {
                p.ParagraphId = null;
                p.TextId = null;
            }
        }

        using var flux = new MemoryStream();
        flux.Write(offre);
        using (var doc = WordprocessingDocument.Open(flux, true))
        {
            var corps = doc.MainDocumentPart!.Document.Body!;
            var debut = corps.Elements<BookmarkStart>().FirstOrDefault(b => b.Name?.Value == signet)
                ?? throw new InvalidOperationException("Offre générée sans repère de chapitre.");
            var numero = debut.Id?.Value;
            foreach (var e in debut.ElementsAfter().TakeWhile(x => !(x is BookmarkEnd f && f.Id?.Value == numero)).ToList()) e.Remove();
            OpenXmlElement point = debut;
            foreach (var e in elements)
            {
                point.InsertAfterSelf(e);
                point = e;
            }
            doc.MainDocumentPart.Document.Save();
        }
        return flux.ToArray();
    }

    // Éléments d'un chapitre : du paragraphe qui porte son signet (ou qui le suit) jusqu'au début du chapitre suivant.
    // Vaut pour les offres converties par Word (signet dans le premier paragraphe) comme pour les offres générées
    // (signet entre les paragraphes). null si le signet est absent.
    internal static List<OpenXmlElement>? ElementsDuChapitre(OpenXmlCompositeElement corps, string signet)
    {
        var enfants = corps.ChildElements.ToList();
        var debut = enfants.FindIndex(e => Signet(e) == signet);
        if (debut < 0) return null;
        var elements = new List<OpenXmlElement>();
        if (enfants[debut] is not BookmarkStart) elements.Add(enfants[debut]);
        for (var i = debut + 1; i < enfants.Count && Signet(enfants[i]) is null; i++)
            if (enfants[i] is not (SectionProperties or BookmarkStart or BookmarkEnd)) elements.Add(enfants[i]);
        return elements;
    }

    private static string? Signet(OpenXmlElement e) =>
        (e is BookmarkStart seul ? new[] { seul } : e.Descendants<BookmarkStart>())
            .Select(b => b.Name?.Value).FirstOrDefault(n => n is not null && n.StartsWith("Chapitre_", StringComparison.Ordinal));

    // ---------- 2 à 4. Blocs répétés puis mots-clés ----------
    internal static void Remplir(OpenXmlCompositeElement corps, ContenuOffre contenu)
    {
        foreach (var p in corps.Descendants<Paragraph>().ToList())
        {
            Recoller(p);
            foreach (var r in p.Descendants<Run>().ToList()) Isoler(r, Structure);
        }
        Bloc(corps, "DETAIL", contenu.Details, vertical: false);
        Bloc(corps, "DETAILPRIX", contenu.Prix, vertical: !contenu.PrixHorizontal);
        Bloc(corps, "DETAILFRAIS", contenu.Frais, vertical: false);

        // Balises <US> restées hors d'une ligne de prix (présentation verticale) : retirées
        foreach (var r in corps.Descendants<Run>().Where(x => EstBalise(x, "<US>") || EstBalise(x, "<\\US>")).ToList()) r.Remove();

        // Hors des blocs : valeurs du devis, puis du premier élément, de la première hypothèse et du premier frais
        var valeurs = new Dictionary<string, string>(contenu.MotsCles);
        foreach (var premiere in new[] { contenu.Details, contenu.Prix, contenu.Frais }.Where(l => l.Count > 0).Select(l => l[0]))
            foreach (var (cle, valeur) in premiere)
                if (cle != OffreRegles.SansUniteSuivante) valeurs.TryAdd(cle, valeur.Trim());
        foreach (var t in corps.Descendants<Text>().ToList()) Remplacer(t, valeurs, sansEspaces: false);
        foreach (var t in corps.Descendants<Text>().ToList()) Eclater(t);
    }

    // Une balise coupée par Word en plusieurs morceaux de texte (« < » puis « \DETAILPRIX> ») revient dans le premier
    internal static void Recoller(Paragraph p)
    {
        var textes = p.Descendants<Text>().ToList();
        if (textes.Count < 2) return;
        var tout = string.Concat(textes.Select(t => t.Text));
        if (!tout.Contains('<')) return;
        var proprietaire = new int[tout.Length];
        for (int i = 0, position = 0; i < textes.Count; position += textes[i].Text.Length, i++)
            Array.Fill(proprietaire, i, position, textes[i].Text.Length);
        var change = false;
        foreach (Match m in Balise.Matches(tout))
        {
            if (proprietaire[m.Index] == proprietaire[m.Index + m.Length - 1]) continue;
            Array.Fill(proprietaire, proprietaire[m.Index], m.Index, m.Length);
            change = true;
        }
        if (!change) return;
        var morceaux = textes.Select(_ => new StringBuilder()).ToList();
        for (var i = 0; i < tout.Length; i++) morceaux[proprietaire[i]].Append(tout[i]);
        for (var i = 0; i < textes.Count; i++)
        {
            textes[i].Text = morceaux[i].ToString();
            textes[i].Space = SpaceProcessingModeValues.Preserve;
        }
    }

    // Chaque balise reconnue devient un morceau de texte à elle seule (même mise en forme), pour pouvoir couper,
    // recopier ou retirer ce qui l'entoure
    internal static void Isoler(Run run, Regex balises)
    {
        if (!run.Elements<Text>().Any(t => balises.IsMatch(t.Text))) return;
        var contenu = run.ChildElements.Where(e => e is not RunProperties).ToList();
        if (contenu.Count == 1 && contenu[0] is Text seul && balises.Match(seul.Text) is { Success: true } entier
            && entier.Length == seul.Text.Length) return;

        var morceaux = new List<Run>();
        Run? courant = null;
        Run Nouveau()
        {
            var r = new Run();
            if (run.RunProperties is { } mise) r.Append(mise.CloneNode(true));
            morceaux.Add(r);
            return r;
        }
        foreach (var e in contenu)
        {
            if (e is Text t && balises.IsMatch(t.Text))
            {
                var position = 0;
                foreach (Match m in balises.Matches(t.Text))
                {
                    if (m.Index > position) (courant ??= Nouveau()).Append(Texte(t.Text[position..m.Index]));
                    Nouveau().Append(Texte(m.Value));
                    courant = null;
                    position = m.Index + m.Length;
                }
                if (position < t.Text.Length) (courant ??= Nouveau()).Append(Texte(t.Text[position..]));
            }
            else
            {
                e.Remove();
                (courant ??= Nouveau()).Append(e);
            }
        }
        foreach (var r in morceaux) run.InsertBeforeSelf(r);
        run.Remove();
    }

    private static Text Texte(string texte) => new(texte) { Space = SpaceProcessingModeValues.Preserve };

    private static bool EstBalise(OpenXmlElement e, string balise) =>
        e is Run r && r.ChildElements.Where(c => c is not RunProperties).ToList() is [Text t] && t.Text == balise;

    // Un bloc : de la balise de début à la balise de fin (même paragraphe ou paragraphes suivants). Sans balise de fin,
    // le bloc s'arrête à la fin du paragraphe.
    private static void Bloc(OpenXmlCompositeElement corps, string nom, IReadOnlyList<IReadOnlyDictionary<string, string>> lignes, bool vertical)
    {
        string balDebut = $"<{nom}>", balFin = $"<\\{nom}>";
        for (var garde = 0; garde < 100; garde++)
        {
            var debut = corps.Descendants<Run>().FirstOrDefault(r => EstBalise(r, balDebut));
            if (debut is null) break;
            if (debut.Parent is not Paragraph pDebut)   // balise dans un lien, un champ… : retirée, bloc ignoré
            {
                debut.Remove();
                continue;
            }
            var paragraphes = new List<Paragraph> { pDebut };
            var fin = debut.ElementsAfter().FirstOrDefault(e => EstBalise(e, balFin));
            if (fin is null)
            {
                var suite = new List<Paragraph>();
                foreach (var e in pDebut.ElementsAfter())
                {
                    if (e is not Paragraph p) break;
                    suite.Add(p);
                    fin = p.ChildElements.FirstOrDefault(c => EstBalise(c, balFin));
                    if (fin is not null) break;
                }
                if (fin is not null) paragraphes.AddRange(suite);
            }

            if (lignes.Count == 0) Retirer(debut, fin, paragraphes);
            else if (vertical) Colonnes(debut, fin, paragraphes, lignes);
            else Lignes(debut, fin, paragraphes, lignes, nom == "DETAILPRIX");
        }
        // Balises de fin restées seules
        foreach (var r in corps.Descendants<Run>().Where(x => EstBalise(x, balFin)).ToList()) r.Remove();
    }

    // Bloc sans donnée : tout est retiré de la balise de début à la balise de fin ; ce qui précède et ce qui suit se rejoignent
    private static void Retirer(OpenXmlElement debut, OpenXmlElement? fin, List<Paragraph> paragraphes)
    {
        var suite = fin?.ElementsAfter().ToList() ?? [];
        foreach (var e in debut.ElementsAfter().ToList())
            if (paragraphes.Count > 1 || !suite.Contains(e)) e.Remove();
        if (paragraphes.Count > 1)
        {
            foreach (var e in suite)
            {
                e.Remove();
                paragraphes[0].Append(e);
            }
            foreach (var p in paragraphes.Skip(1)) p.Remove();
        }
        debut.Remove();
    }

    // Une copie du bloc par ligne, chacune dans de nouveaux paragraphes à la suite (DecodeDetail, DecodePrixHorizontal, DecodeFrais)
    private static void Lignes(OpenXmlElement debut, OpenXmlElement? fin, List<Paragraph> paragraphes,
        IReadOnlyList<IReadOnlyDictionary<string, string>> lignes, bool prix)
    {
        Paragraph pDebut = paragraphes[0], pFin = paragraphes[^1];
        int iDebut = pDebut.ChildElements.ToList().IndexOf(debut), iFin = fin is null ? -1 : pFin.ChildElements.ToList().IndexOf(fin);
        var suite = fin?.ElementsAfter().ToList() ?? [];

        // Copies prises avant tout remplacement : le contenu du bloc seul, sans ce qui précède ni ce qui suit
        var copies = new List<List<Paragraph>>();
        for (var k = 1; k < lignes.Count; k++)
        {
            var copie = paragraphes.Select(p => (Paragraph)p.CloneNode(true)).ToList();
            if (iFin >= 0) foreach (var e in copie[^1].ChildElements.Skip(iFin).ToList()) e.Remove();
            foreach (var e in copie[0].ChildElements.Take(iDebut + 1).Where(c => c is not ParagraphProperties).ToList()) e.Remove();
            copies.Add(copie);
        }

        debut.Remove();
        fin?.Remove();
        if (copies.Count > 0)   // ce qui suivait la balise de fin se retrouve après la dernière copie
            foreach (var e in suite)
            {
                e.Remove();
                copies[^1][^1].Append(e);
            }
        OpenXmlElement point = pFin;
        foreach (var p in copies.SelectMany(c => c))
        {
            point.InsertAfterSelf(p);
            point = p;
        }

        for (var k = 0; k < lignes.Count; k++)
        {
            var cible = k == 0 ? paragraphes : copies[k - 1];
            if (prix) UniteSuivante(cible, garder: !lignes[k].ContainsKey(OffreRegles.SansUniteSuivante));
            foreach (var t in cible.SelectMany(p => p.Descendants<Text>()).ToList()) Remplacer(t, lignes[k], sansEspaces: true);
        }
    }

    // <US>…<\US> : le prix à l'unité suivante. Nul : tout le passage est retiré ; sinon seules les balises le sont.
    private static void UniteSuivante(IEnumerable<Paragraph> paragraphes, bool garder)
    {
        foreach (var p in paragraphes)
            for (var garde = 0; garde < 20; garde++)
            {
                var debut = p.ChildElements.FirstOrDefault(e => EstBalise(e, "<US>"));
                if (debut is null) break;
                var fin = debut.ElementsAfter().FirstOrDefault(e => EstBalise(e, "<\\US>"));
                if (!garder && fin is not null)
                    foreach (var e in debut.ElementsAfter().TakeWhile(c => c != fin).ToList()) e.Remove();
                debut.Remove();
                fin?.Remove();
            }
    }

    // Présentation verticale (DecodePrixVertical) : dans chaque ligne du bloc, ce qui va du premier mot-clé à la fin de
    // la ligne est recopié une fois par hypothèse, à la suite, après une tabulation
    private static void Colonnes(OpenXmlElement debut, OpenXmlElement? fin, List<Paragraph> paragraphes,
        IReadOnlyList<IReadOnlyDictionary<string, string>> lignes)
    {
        foreach (var p in paragraphes)
        {
            foreach (var r in p.Elements<Run>().ToList()) Isoler(r, MotCle);
            var contenu = p.ChildElements.Where(e => e is not ParagraphProperties).ToList();
            if (p == paragraphes[0]) contenu = contenu.SkipWhile(e => e != debut).Skip(1).ToList();
            if (fin is not null && p == paragraphes[^1]) contenu = contenu.TakeWhile(e => e != fin).ToList();
            var morceau = contenu.SkipWhile(e => !(e is Run r && MotCle.IsMatch(r.InnerText))).ToList();
            if (morceau.Count == 0) continue;

            var point = morceau[^1];
            for (var k = 1; k < lignes.Count; k++)
            {
                var copie = morceau.Select(e => e.CloneNode(true)).ToList();
                var tabulation = new Run(new TabChar());
                point.InsertAfterSelf(tabulation);
                point = tabulation;
                foreach (var e in copie)
                {
                    point.InsertAfterSelf(e);
                    point = e;
                    foreach (var t in e.Descendants<Text>().ToList()) Remplacer(t, lignes[k], sansEspaces: true);
                }
            }
            foreach (var t in morceau.SelectMany(e => e.Descendants<Text>()).ToList()) Remplacer(t, lignes[0], sansEspaces: true);
        }
        debut.Remove();
        fin?.Remove();
    }

    private static void Remplacer(Text texte, IReadOnlyDictionary<string, string> valeurs, bool sansEspaces)
    {
        if (!texte.Text.Contains("<$")) return;
        texte.Text = MotCle.Replace(texte.Text, m =>
            valeurs.TryGetValue(m.Value, out var v) ? Propre(sansEspaces ? v.Trim() : v) : m.Value);
        texte.Space = SpaceProcessingModeValues.Preserve;
    }

    // Valeur sans caractère interdit dans un document ; les retours à la ligne et tabulations sont gardés (voir Eclater)
    private static string Propre(string valeur) =>
        string.Concat(valeur.Replace("\r\n", "\n").Replace('\r', '\n').Where(c => c >= ' ' || c is '\n' or '\t'));

    // Une valeur sur plusieurs lignes (chemin de façonnage, norme) : retours à la ligne et tabulations du document
    private static void Eclater(Text texte)
    {
        if (texte.Text.IndexOfAny(['\n', '\t']) < 0) return;
        var morceau = new StringBuilder();
        void Vider()
        {
            if (morceau.Length == 0) return;
            texte.InsertBeforeSelf(Texte(morceau.ToString()));
            morceau.Clear();
        }
        foreach (var c in texte.Text)
        {
            if (c is not ('\n' or '\t'))
            {
                morceau.Append(c);
                continue;
            }
            Vider();
            texte.InsertBeforeSelf(c == '\n' ? (OpenXmlElement)new Break() : new TabChar());
        }
        Vider();
        texte.Remove();
    }
}
