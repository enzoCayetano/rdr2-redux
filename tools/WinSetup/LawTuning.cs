// The installed Crime and Law Rebalance's .meta files, tuned into a small LML mod of
// our own that loads after it, plus its mods.xml entry. Pure managed XML so the
// installer can run it; nothing here touches the game or the source mod.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace RDR2Coop.Net
{
    public static class LawTuning
    {
        const string MetaFolder = "law_rebalance";
        const string ModFolder = "rdr2coop_law";
        const string ModName = "Co-op Law Overhaul";
        const double RelativeStep = 0.15;
        const double RelativeCap = 0.8;

        // file, xpath, value. Each row is playtest-tuned; a '+' value is relative to
        // the sibling CallOut, so a known witness stays a fixed step above an unknown one.
        static readonly string[][] Rows =
        {
            // Low and Medium crimes (trespass, loitering) give the player four seconds
            // before the law is told, enough to walk away without a chase.
            new[] { "crimeinformation.meta", "//CrimeInformation[Severity='Low' or Severity='Medium']/MinTimeBeforeNotifyLawEnforcement", "4.000000" },
            // A High crime (murder, armed robbery) is reported in two seconds, not one:
            // fast, but still a head start.
            new[] { "crimeinformation.meta", "//CrimeInformation[Severity='High']/MinTimeBeforeNotifyLawEnforcement", "2.000000" },
            // Witnesses investigate from 60 m instead of 45, so a partner across the
            // street is seen without the whole town reacting.
            new[] { "witnessinformation.meta", "//Investigation", "60.000000" },
            // A witness who knows you calls out 0.15 more often, capped at 0.8 so a
            // known face is not a guaranteed alarm.
            new[] { "witnessinformation.meta", "//CallOutKnown", "+0.15" },
            // The base game's own bounty hunters stay away for good: our hunt director
            // answers a bounty now (src/Mod/BountyHunts.cs), and two sets at once is a war.
            new[] { "bountyhunters.meta", "//BountyDispatch/MinBounty", "999999999" },
        };

        public static int Apply(string crimeLawDir, string outDir)
        {
            string installPath = string.IsNullOrEmpty(crimeLawDir) ? null : Path.Combine(crimeLawDir, "install.xml");
            if (installPath == null || !File.Exists(installPath))
                throw new InvalidOperationException("Law overhaul: install.xml is missing from " + crimeLawDir +
                    ". Install Crime and Law Rebalance from Nexus 569 first.");
            string metaDir = Directory.Exists(Path.Combine(crimeLawDir, MetaFolder)) ? Path.Combine(crimeLawDir, MetaFolder) : crimeLawDir;
            foreach (var row in Rows)
                if (!File.Exists(Path.Combine(metaDir, row[0])))
                    throw new InvalidOperationException("Law overhaul: " + row[0] + " is missing from " + metaDir +
                        ". Install Crime and Law Rebalance from Nexus 569 first.");

            var written = new List<string>();
            foreach (var row in Rows)
                if (!written.Contains(row[0])) written.Add(row[0]);

            // Validate the output install.xml before any write, then tune everything in
            // memory, so a missing pair or node cannot leave a half-written mod folder.
            var install = OutputInstall(Load(installPath), written);
            var tuned = new List<XmlDocument>();
            foreach (string file in written)
            {
                var doc = Load(Path.Combine(metaDir, file));
                foreach (var row in Rows)
                    if (row[0] == file) Tune(doc, file, row[1], row[2]);
                tuned.Add(doc);
            }

            // Write the whole folder into a sibling temp first: a failure halfway must not
            // leave a mix of old and new .meta files in the folder mods.xml still enables.
            string tmp = outDir + ".tmp";
            TryDelete(tmp);
            Directory.CreateDirectory(tmp);
            try
            {
                for (int i = 0; i < written.Count; i++) Save(tuned[i], Path.Combine(tmp, written[i]));
                Save(install, Path.Combine(tmp, "install.xml"));
            }
            catch
            {
                TryDelete(tmp);
                throw;
            }

            // Swap the finished folder in whole: the old one is only moved aside, so a
            // failed swap can put it back.
            string old = outDir + ".old";
            TryDelete(old);
            try
            {
                if (Directory.Exists(outDir)) Directory.Move(outDir, old);
                Directory.Move(tmp, outDir);
            }
            catch
            {
                try { if (!Directory.Exists(outDir) && Directory.Exists(old)) Directory.Move(old, outDir); }   // put the old folder back
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                TryDelete(tmp);
                throw;
            }
            TryDelete(old);
            return written.Count;
        }

        static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void Tune(XmlDocument doc, string file, string xpath, string value)
        {
            int at = 0;
            foreach (XmlElement e in doc.SelectNodes(xpath))
            {
                at++;
                if (value[0] != '+') { e.SetAttribute("value", value); continue; }
                var callOut = e.ParentNode.SelectSingleNode("CallOut") as XmlElement;
                if (callOut == null)
                    throw new InvalidOperationException("Law overhaul: " + file + " has a " + e.Name +
                        " with no CallOut sibling (node " + at + ").");
                double baseValue;
                if (!double.TryParse(callOut.GetAttribute("value"), NumberStyles.Float, CultureInfo.InvariantCulture, out baseValue)) continue;
                double tunedValue = Math.Min(RelativeCap, baseValue + RelativeStep);
                e.SetAttribute("value", tunedValue.ToString("0.000000", CultureInfo.InvariantCulture));
            }
        }

        // Keep only the FileReplacement pairs of the files we write, with their game
        // paths copied from the installed mod so they can never drift.
        static XmlDocument OutputInstall(XmlDocument source, List<string> files)
        {
            var doc = (XmlDocument)source.CloneNode(true);
            var found = new bool[files.Count];
            foreach (XmlElement pair in doc.SelectNodes("//FileReplacement"))
            {
                var path = pair.SelectSingleNode("FilePath") as XmlElement;
                int at = path == null ? -1 : files.FindIndex(f => f == Path.GetFileName(path.InnerText.Trim()));
                if (at < 0) { pair.ParentNode.RemoveChild(pair); continue; }
                found[at] = true;
                path.InnerText = files[at];
            }
            for (int i = 0; i < found.Length; i++)
                if (!found[i])
                    throw new InvalidOperationException("Law overhaul: the installed mod's install.xml has no GamePath for " + files[i] + ".");
            var name = doc.SelectSingleNode("//EasyInstall/Name") as XmlElement;
            if (name != null) name.InnerText = ModName;
            return doc;
        }

        public static void RegisterInModsXml(string modsXmlPath)
        {
            XmlDocument doc;
            if (File.Exists(modsXmlPath))
            {
                if (!File.Exists(modsXmlPath + ".bak")) File.Copy(modsXmlPath, modsXmlPath + ".bak");
                doc = Load(modsXmlPath);
            }
            else
            {
                doc = new XmlDocument();
                doc.AppendChild(doc.CreateElement("ModsManager"));
            }

            var root = doc.DocumentElement;
            var mods = root.SelectSingleNode("Mods") as XmlElement ?? Add(doc, root, "Mods");
            var order = root.SelectSingleNode("LoadOrder") as XmlElement ?? Add(doc, root, "LoadOrder");

            var entries = new List<XmlElement>();
            foreach (XmlElement m in mods.SelectNodes("Mod[@folder='" + ModFolder + "']")) entries.Add(m);
            if (entries.Count == 0)
            {
                var mod = doc.CreateElement("Mod");
                mod.SetAttribute("folder", ModFolder);
                Child(doc, mod, "Name", ModName);
                Child(doc, mod, "Enabled", "true");
                Child(doc, mod, "Overwrite", "false");
                mod.AppendChild(doc.CreateElement("DisabledGroups"));
                mods.AppendChild(mod);
            }
            else
            {
                for (int i = 1; i < entries.Count; i++) mods.RemoveChild(entries[i]);
                var enabled = entries[0].SelectSingleNode("Enabled") as XmlElement ?? Add(doc, entries[0], "Enabled");
                enabled.InnerText = "true";
            }

            var placed = new List<XmlElement>();
            foreach (XmlElement m in order.SelectNodes("Mod[normalize-space()='" + ModFolder + "']")) placed.Add(m);
            if (placed.Count == 0)
            {
                var entry = doc.CreateElement("Mod");
                entry.InnerText = ModFolder;
                var crime = order.SelectSingleNode("Mod[normalize-space()='crime_law']");
                if (crime != null) order.InsertAfter(entry, crime);
                else order.InsertBefore(entry, order.FirstChild);
            }
            else
            {
                for (int i = 1; i < placed.Count; i++) order.RemoveChild(placed[i]);
                var crime = order.SelectSingleNode("Mod[normalize-space()='crime_law']");
                var previous = placed[0].PreviousSibling;
                while (previous != null && previous.NodeType != XmlNodeType.Element) previous = previous.PreviousSibling;
                if (crime != null && previous != crime) order.InsertAfter(placed[0], crime);
            }

            SaveAtomic(doc, modsXmlPath);
        }

        public static void UnregisterFromModsXml(string modsXmlPath)
        {
            if (!File.Exists(modsXmlPath)) return;
            var doc = Load(modsXmlPath);
            var mods = new List<XmlElement>();
            foreach (XmlElement mod in doc.SelectNodes("//Mods/Mod[@folder='" + ModFolder + "']")) mods.Add(mod);
            foreach (var mod in mods) mod.ParentNode.RemoveChild(mod);
            var entries = new List<XmlElement>();
            foreach (XmlElement entry in doc.SelectNodes("//LoadOrder/Mod[normalize-space()='" + ModFolder + "']")) entries.Add(entry);
            foreach (var entry in entries) entry.ParentNode.RemoveChild(entry);
            SaveAtomic(doc, modsXmlPath);
        }

        static XmlElement Add(XmlDocument doc, XmlElement parent, string name)
        {
            var child = doc.CreateElement(name);
            parent.AppendChild(child);
            return child;
        }

        static void Child(XmlDocument doc, XmlElement parent, string name, string text)
        {
            var child = doc.CreateElement(name);
            child.InnerText = text;
            parent.AppendChild(child);
        }

        static XmlDocument Load(string path)
        {
            var doc = new XmlDocument();
            doc.Load(path);
            return doc;
        }

        static void Save(XmlDocument doc, string path)
        {
            var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
            using (var writer = XmlWriter.Create(path, settings)) doc.Save(writer);
        }

        // A crash mid-save must never truncate mods.xml: write a sibling temp and swap.
        static void SaveAtomic(XmlDocument doc, string path)
        {
            string temp = path + ".tmp";
            try
            {
                Save(doc, temp);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
