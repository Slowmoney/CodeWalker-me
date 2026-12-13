using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace CodeWalker.GameFiles
{
    [TypeConverter(typeof(ExpandableObjectConverter))] public class GtxdFile : GameFile, PackedFile
    {

        public RbfFile Rbf { get; set; }


        public Dictionary<string, string> TxdRelationships { get; set; }




        public GtxdFile() : base(null, GameFileType.Gtxd)
        {
        }
        public GtxdFile(RpfFileEntry entry) : base(entry, GameFileType.Gtxd)
        {
        }



        public void Load(byte[] data, RpfFileEntry entry)
        {
            RpfFileEntry = entry;
            Name = entry.Name;
            FilePath = Name;


            if (entry.NameLower.EndsWith(".ymt"))
            {
                MemoryStream ms = new MemoryStream(data);
                if (RbfFile.IsRBF(ms))
                {
                    Rbf = new RbfFile();
                    var rbfstruct = Rbf.Load(ms);

                    if (rbfstruct.Name == "CMapParentTxds")
                    {
                        LoadTxdRelationships(rbfstruct);
                    }

                    Loaded = true;
                    return;
                }
                else
                {
                    //not an RBF file...
                }
            }
            else if (entry.NameLower.EndsWith(".meta"))
            {
                //required for update\x64\dlcpacks\mpheist\dlc.rpf\common\data\gtxd.meta and update\x64\dlcpacks\mpluxe\dlc.rpf\common\data\gtxd.meta
                string xml = TextUtil.GetUTF8Text(data);

                LoadTxdRelationships(xml);
                Loaded = true;
            }


        }


        private void LoadTxdRelationships(RbfStructure rbfstruct)
        {

            TxdRelationships = new Dictionary<string, string>();
            //StringBuilder sblist = new StringBuilder();
            foreach (var child in rbfstruct.Children)
            {
                var childstruct = child as RbfStructure;
                if ((childstruct != null) && (childstruct.Name == "txdRelationships"))
                {
                    foreach (var txdrel in childstruct.Children)
                    {
                        var txdrelstruct = txdrel as RbfStructure;
                        if ((txdrelstruct != null) && (txdrelstruct.Name == "item"))
                        {
                            string parentstr = string.Empty;
                            string childstr = string.Empty;
                            foreach (var item in txdrelstruct.Children)
                            {
                                var itemstruct = item as RbfStructure;
                                if ((itemstruct != null))
                                {
                                    var strbytes = itemstruct.Children[0] as RbfBytes;
                                    string thisstr = string.Empty;
                                    if (strbytes != null)
                                    {
                                        thisstr = Encoding.ASCII.GetString(strbytes.Value).Replace("\0", "");
                                    }
                                    switch (item.Name)
                                    {
                                        case "parent":
                                            parentstr = thisstr;
                                            break;
                                        case "child":
                                            childstr = thisstr;
                                            break;
                                    }
                                }

                            }
                            if ((!string.IsNullOrEmpty(parentstr)) && (!string.IsNullOrEmpty(childstr)))
                            {
                                if (!TxdRelationships.ContainsKey(childstr))
                                {
                                    TxdRelationships.Add(childstr, parentstr);
                                }
                                else
                                {
                                }
                                //sblist.AppendLine(childstr + ": " + parentstr);
                            }
                        }
                    }
                }
            }
            //string alltxdmap = sblist.ToString();
            //if (!string.IsNullOrEmpty(alltxdmap))
            //{
            //}

        }



        /// <summary>
        /// Parses a loose gtxd.meta (CMapParentTxds XML), e.g. from an alt:V / FiveM resource.
        /// Returns (child, parent) pairs in file order, names trimmed, lowercased and without a
        /// ".ytd" extension. Tolerant to element name case, comments and a BOM. Duplicates are kept
        /// (the caller decides what to do with them); empty/self-referencing items are dropped.
        /// </summary>
        public static List<KeyValuePair<string, string>> ParseTxdRelationshipsXml(string xml)
        {
            var result = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(xml)) return result;

            XmlDocument xmldoc = new XmlDocument();
            xmldoc.LoadXml(xml.TrimStart('﻿'));

            Func<string, string> clean = (s) =>
            {
                s = (s ?? string.Empty).Trim().ToLowerInvariant();
                if (s.EndsWith(".ytd")) s = s.Substring(0, s.Length - 4);
                return s;
            };

            foreach (XmlNode root in xmldoc.ChildNodes)
            {
                if ((root.NodeType != XmlNodeType.Element) || !string.Equals(root.Name, "CMapParentTxds", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (XmlNode rels in root.ChildNodes)
                {
                    if ((rels.NodeType != XmlNodeType.Element) || !string.Equals(rels.Name, "txdRelationships", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (XmlNode item in rels.ChildNodes)
                    {
                        if ((item.NodeType != XmlNodeType.Element) || !string.Equals(item.Name, "Item", StringComparison.OrdinalIgnoreCase)) continue;
                        string parentstr = null;
                        string childstr = null;
                        foreach (XmlNode f in item.ChildNodes)
                        {
                            if (f.NodeType != XmlNodeType.Element) continue;
                            if (string.Equals(f.Name, "parent", StringComparison.OrdinalIgnoreCase)) parentstr = clean(f.InnerText);
                            else if (string.Equals(f.Name, "child", StringComparison.OrdinalIgnoreCase)) childstr = clean(f.InnerText);
                        }
                        if (string.IsNullOrEmpty(parentstr) || string.IsNullOrEmpty(childstr)) continue;
                        if (parentstr == childstr) continue;
                        result.Add(new KeyValuePair<string, string>(childstr, parentstr));
                    }
                }
            }
            return result;
        }


        private void LoadTxdRelationships(string xml)
        {
            XmlDocument xmldoc = new XmlDocument();
            xmldoc.LoadXml(xml); //maybe better load xml.ToLower() and use "cmapparenttxds/txdrelationships/item" as xpath?
            XmlNodeList items = xmldoc.SelectNodes("CMapParentTxds/txdRelationships/Item | CMapParentTxds/txdRelationships/item");

            TxdRelationships = new Dictionary<string, string>();
            for (int i = 0; i < items.Count; i++)
            {
                string parentstr = Xml.GetChildInnerText(items[i], "parent");
                string childstr = Xml.GetChildInnerText(items[i], "child");

                if ((!string.IsNullOrEmpty(parentstr)) && (!string.IsNullOrEmpty(childstr)))
                {
                    if (!TxdRelationships.ContainsKey(childstr))
                    {
                        TxdRelationships.Add(childstr, parentstr);
                    }
                }
            }
        }

    }
}
