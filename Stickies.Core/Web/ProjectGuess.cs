using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Stickies.Core.Web
{
    /// <summary>
    /// Which project on the web a folder probably belongs to, by its words: "P:\2026\Rebase 5 kool\Revit" and "Rebase tn 5
    /// koolimaja". Only the choice that stands ready when the user is asked, and none when it is not clear.
    /// </summary>
    public static class ProjectGuess
    {
        /// <summary>Shorter than this together, the shared words say nothing ("EN", "2").</summary>
        private const int Enough = 4;

        /// <param name="names">The folder's path and the model's name, in any order.</param>
        public static WebProject Best(IEnumerable<WebProject> projects, params string[] names)
        {
            var here = new HashSet<string>(names.SelectMany(Words));
            var all = projects.Select(p => new { Project = p, Words = new HashSet<string>(Words(p.Name)) }).ToList();
            // A word two projects share tells neither of them.
            var common = new HashSet<string>(all.SelectMany(p => p.Words).GroupBy(w => w).Where(g => g.Count() > 1).Select(g => g.Key));
            var best = all.Select(p => new { p.Project, Score = p.Words.Where(w => !common.Contains(w) && here.Contains(w)).Sum(w => w.Length) })
                .Where(p => p.Score >= Enough).OrderByDescending(p => p.Score).Take(2).ToList();
            return best.Count == 0 || (best.Count == 2 && best[0].Score == best[1].Score) ? null : best[0].Project;
        }

        private static IEnumerable<string> Words(string text)
        {
            var word = new StringBuilder();
            foreach (var c in (text ?? "").Normalize(NormalizationForm.FormD))
            {
                if (char.IsLetterOrDigit(c)) word.Append(char.ToLowerInvariant(c));
                else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && word.Length > 0) // õ is the same as o
                {
                    yield return word.ToString();
                    word.Clear();
                }
            }
            if (word.Length > 0) yield return word.ToString();
        }
    }
}
