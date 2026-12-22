using CodeWalker.GameFiles;
using System.Numerics;
using CodeWalker.Mathematics;
using System;
using System.Collections.Generic;
using System.Drawing;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace CodeWalker.Project.Panels
{
    /// <summary>
    /// An "Extensions" editor: a list of the extensions (CExtensionDef*) of an entity / archetype / ytyp, add / delete,
    /// and a field editor for the selected one. The fields are built from the properties of the extension's data
    /// structure, so every extension type that has simple fields (hashes, numbers, vectors, enums, flags) can be edited.
    /// </summary>
    public class ExtensionsEditorControl : UserControl
    {
        //set by the host panel
        public Func<MetaWrapper[]> GetExtensions;
        public Action<MetaWrapper[]> SetExtensions;
        public Action Changed;
        public object SyncRoot = new object();

        //every extension type CodeWalker can read and write (vanilla ymaps only put the first three on entities,
        //the rest are normally archetype extensions in a ytyp)
        private static readonly Type[] ExtensionTypes =
        {
            typeof(MCExtensionDefDoor),
            typeof(MCExtensionDefSpawnPointOverride),
            typeof(MCExtensionDefLightEffect),
            typeof(MCExtensionDefParticleEffect),
            typeof(MCExtensionDefAudioCollisionSettings),
            typeof(MCExtensionDefAudioEmitter),
            typeof(MCExtensionDefExplosionEffect),
            typeof(MCExtensionDefLadder),
            typeof(MCExtensionDefBuoyancy),
            typeof(MCExtensionDefExpression),
            typeof(MCExtensionDefLightShaft),
            typeof(MCExtensionDefSpawnPoint),
            typeof(MCExtensionDefWindDisturbance),
            typeof(MCExtensionDefProcObject),
            typeof(MCExtensionDefDecal),
            typeof(MCExtensionDefSwayableEffect),
            typeof(MCExtensionDefClimbHandHold),
            typeof(MCExtensionDefWalkDontWalk),
            typeof(MCExtensionDefLight),
            typeof(MCExtensionDefScript),
            typeof(MCExtensionDefScrollbars),
        };

        //byte fields that are really booleans in the metadata
        private static readonly HashSet<string> BoolFields = new HashSet<string>
        {
            "canGetOffAtTop", "canGetOffAtBottom", "initialiseOnCollision", "scaleBySunIntensity", "enableLimitAngle",
            "startsLocked", "canBreak", "highPri", "extendedRange", "shortRange", "ptFxIsTriggered", "ptFxHasTint",
        };

        private ListBox extList;
        private ComboBox extTypeCombo;
        private Button extAddButton;
        private Button extDeleteButton;
        private Label extHeaderLabel;
        private Panel extFieldsPanel;

        private MetaWrapper extCurrent;
        private object extBoxed; //boxed copy of the extension's data structure; edited in place, then written back
        private FieldInfo extDataField;
        private bool extPopulating;

        public ExtensionsEditorControl()
        {
            var page = this;

            extList = new ListBox { Location = new Point(8, 8), Size = new Size(250, 330), HorizontalScrollbar = true, IntegralHeight = false };
            extList.SelectedIndexChanged += (s, e) => ExtensionSelected();

            extTypeCombo = new ComboBox { Location = new Point(8, 346), Size = new Size(170, 21), DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var t in ExtensionTypes) extTypeCombo.Items.Add(t.Name.Replace("MCExtensionDef", ""));
            extTypeCombo.SelectedIndex = 0;

            extAddButton = new Button { Location = new Point(184, 345), Size = new Size(74, 23), Text = "Add" };
            extAddButton.Click += (s, e) => AddExtension();

            extDeleteButton = new Button { Location = new Point(8, 374), Size = new Size(250, 23), Text = "Delete selected extension" };
            extDeleteButton.Click += (s, e) => DeleteExtension();

            extHeaderLabel = new Label { Location = new Point(270, 10), Size = new Size(280, 16), AutoSize = false, Text = "" };

            extFieldsPanel = new Panel { Location = new Point(268, 30), Size = new Size(280, 368), AutoScroll = true, BorderStyle = BorderStyle.FixedSingle };

            page.Controls.Add(extList);
            page.Controls.Add(extTypeCombo);
            page.Controls.Add(extAddButton);
            page.Controls.Add(extDeleteButton);
            page.Controls.Add(extHeaderLabel);
            page.Controls.Add(extFieldsPanel);
        }

        private MetaWrapper[] GetCurrentExtensions()
        {
            return GetExtensions?.Invoke();
        }

        private void SetCurrentExtensions(MetaWrapper[] exts)
        {
            if (exts != null && exts.Length == 0) exts = null;
            SetExtensions?.Invoke(exts);
        }

        private static string ExtensionText(MetaWrapper ext)
        {
            if (ext == null) return "(unsupported extension type)";
            string ts = null;
            try { ts = ext.ToString(); } catch { }
            return string.IsNullOrEmpty(ts) ? ext.GetType().Name.Replace("MCExtensionDef", "") : ts;
        }

        private object extShownEntity;
        private MetaWrapper[] extShownArray;

        private bool extCanEdit;

        /// <summary>Shows the extensions of <paramref name="key"/> (the entity / archetype being edited; null for none)</summary>
        public void Bind(object key, bool force = false)
        {
            if (extList == null) return;
            var shown = (key != null) ? GetCurrentExtensions() : null;
            //this is called whenever the entity is refreshed (eg while it is moved): don't rebuild the editor then
            if (!force && (key == extShownEntity) && (shown == extShownArray)) return;
            extShownEntity = key;
            extShownArray = shown;
            extPopulating = true;
            extList.BeginUpdate();
            extList.Items.Clear();
            var exts = shown;
            if (exts != null)
            {
                foreach (var ext in exts) extList.Items.Add(ExtensionText(ext));
            }
            extList.EndUpdate();
            extPopulating = false;

            bool has = (key != null);
            extCanEdit = has;
            extAddButton.Enabled = has;
            extTypeCombo.Enabled = has;
            if (extList.Items.Count > 0) extList.SelectedIndex = 0;
            else ExtensionSelected();
        }

        private void ExtensionSelected()
        {
            if (extPopulating) return;
            var exts = GetCurrentExtensions();
            int idx = extList.SelectedIndex;
            extCurrent = ((exts != null) && (idx >= 0) && (idx < exts.Length)) ? exts[idx] : null;
            extDeleteButton.Enabled = (extCurrent != null) || (idx >= 0);
            BuildExtensionFields();
        }

        private void AddExtension()
        {
            if (!extCanEdit) return;
            int ti = extTypeCombo.SelectedIndex;
            if ((ti < 0) || (ti >= ExtensionTypes.Length)) return;
            var ext = (MetaWrapper)Activator.CreateInstance(ExtensionTypes[ti]);

            lock (SyncRoot)
            {
                var old = GetCurrentExtensions();
                var list = (old != null) ? new List<MetaWrapper>(old) : new List<MetaWrapper>();
                list.Add(ext);
                SetCurrentExtensions(list.ToArray());
            }
            Changed?.Invoke();

            Bind(extShownEntity, true);
            extList.SelectedIndex = extList.Items.Count - 1;
        }

        private void DeleteExtension()
        {
            int idx = extList.SelectedIndex;
            var old = GetCurrentExtensions();
            if ((old == null) || (idx < 0) || (idx >= old.Length)) return;

            lock (SyncRoot)
            {
                var list = new List<MetaWrapper>(old);
                list.RemoveAt(idx);
                SetCurrentExtensions(list.ToArray());
            }
            Changed?.Invoke();

            Bind(extShownEntity, true);
            if (extList.Items.Count > 0) extList.SelectedIndex = Math.Min(idx, extList.Items.Count - 1);
        }


        private void ClearExtensionFields()
        {
            foreach (Control c in extFieldsPanel.Controls) c.Dispose();
            extFieldsPanel.Controls.Clear();
        }

        private void BuildExtensionFields()
        {
            extPopulating = true;
            ClearExtensionFields();
            extBoxed = null;
            extDataField = null;

            if (extCurrent == null)
            {
                extHeaderLabel.Text = (extList.SelectedIndex >= 0) ? "This extension type can't be edited here (it is kept as is)" : "";
                extPopulating = false;
                return;
            }

            extDataField = extCurrent.GetType().GetField("_Data", BindingFlags.Public | BindingFlags.Instance);
            if (extDataField == null)
            {
                extHeaderLabel.Text = "No editable data";
                extPopulating = false;
                return;
            }

            extBoxed = extDataField.GetValue(extCurrent);
            extHeaderLabel.Text = extCurrent.GetType().Name.Replace("MCExtensionDef", "CExtensionDef");

            int y = 6;
            foreach (var prop in extBoxed.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite) continue;
                if (prop.Name.StartsWith("Unused", StringComparison.Ordinal)) continue;
                var ctl = CreateFieldControl(prop);
                if (ctl == null) continue;

                bool wide = (ctl is CheckBox);
                if (!wide)
                {
                    var lbl = new Label { Text = prop.Name, Location = new Point(6, y + 3), AutoSize = true };
                    extFieldsPanel.Controls.Add(lbl);
                    ctl.Location = new Point(110, y);
                    ctl.Width = 150;
                }
                else
                {
                    ctl.Location = new Point(6, y);
                    ctl.Width = 250;
                }
                extFieldsPanel.Controls.Add(ctl);
                y += 26;
            }

            //string fields live on the wrapper itself (fxName, decalName, scriptName...)
            foreach (var sp in extCurrent.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if ((sp.PropertyType != typeof(string)) || !sp.CanRead || !sp.CanWrite) continue;
                var prop = sp;
                var lbl = new Label { Text = prop.Name, Location = new Point(6, y + 3), AutoSize = true };
                var tb = new TextBox { Text = (string)prop.GetValue(extCurrent) ?? "", Location = new Point(110, y), Width = 150 };
                tb.TextChanged += (s, e) =>
                {
                    if (extPopulating || (extCurrent == null)) return;
                    lock (SyncRoot) { prop.SetValue(extCurrent, tb.Text); }
                    Changed?.Invoke();
                    int i = extList.SelectedIndex;
                    if ((i >= 0) && (i < extList.Items.Count))
                    {
                        extPopulating = true;
                        extList.Items[i] = ExtensionText(extCurrent);
                        extList.SelectedIndex = i;
                        extPopulating = false;
                    }
                };
                extFieldsPanel.Controls.Add(lbl);
                extFieldsPanel.Controls.Add(tb);
                y += 26;
            }

            //light effects own a list of light attributes: shown, not editable in this panel
            var le = extCurrent as MCExtensionDefLightEffect;
            if (le != null)
            {
                var lbl = new Label
                {
                    Text = "Light attributes: " + (le.instances?.Length ?? 0) + " (kept as is)",
                    Location = new Point(6, y + 3),
                    AutoSize = true
                };
                extFieldsPanel.Controls.Add(lbl);
            }
            extPopulating = false;
        }

        private Control CreateFieldControl(PropertyInfo prop)
        {
            var t = prop.PropertyType;
            object val = prop.GetValue(extBoxed);

            if (t == typeof(byte) && BoolFields.Contains(prop.Name))
            {
                var cb = new CheckBox { Text = prop.Name, Checked = ((byte)val) != 0, AutoSize = true };
                cb.CheckedChanged += (s, e) => ApplyField(prop, (byte)(cb.Checked ? 1 : 0), null);
                return cb;
            }
            if (t.IsEnum && !t.IsDefined(typeof(FlagsAttribute), false))
            {
                var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var ev in Enum.GetValues(t)) combo.Items.Add(ev);
                combo.SelectedItem = val;
                combo.SelectedIndexChanged += (s, e) => { if (combo.SelectedItem != null) ApplyField(prop, combo.SelectedItem, null); };
                return combo;
            }

            string text = FieldToText(t, val);
            if (text == null) return null; //arrays and nested structures can't be edited with a text box

            var tb = new TextBox { Text = text };
            tb.TextChanged += (s, e) => ApplyField(prop, null, tb);
            return tb;
        }

        private static string FieldToText(Type t, object val)
        {
            if (t == typeof(MetaHash)) return ((MetaHash)val).ToCleanString();
            if (t == typeof(float)) return FloatUtil.ToString((float)val);
            if (t == typeof(Vector3)) return FloatUtil.GetVector3String((Vector3)val);
            if (t == typeof(Vector4)) return FloatUtil.GetVector4String((Vector4)val);
            if (t.IsEnum) return Convert.ToInt64(val, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture); //flags
            if (t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(ushort) ||
                t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(ulong))
                return Convert.ToString(val, CultureInfo.InvariantCulture);
            return null;
        }

        private static bool TextToField(Type t, string text, out object result)
        {
            result = null;
            try
            {
                if (t == typeof(MetaHash))
                {
                    uint hash;
                    if (string.IsNullOrWhiteSpace(text)) hash = 0;
                    else if (!uint.TryParse(text, out hash)) //don't re-hash hashes
                    {
                        hash = JenkHash.GenHash(text);
                        JenkIndex.Ensure(text);
                    }
                    result = new MetaHash(hash);
                    return true;
                }
                if (t == typeof(float)) { result = FloatUtil.Parse(text); return true; }
                if (t == typeof(Vector3)) { result = FloatUtil.ParseVector3String(text); return true; }
                if (t == typeof(Vector4)) { result = FloatUtil.ParseVector4String(text); return true; }
                if (t.IsEnum)
                {
                    long l;
                    if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return false;
                    result = Enum.ToObject(t, l);
                    return true;
                }
                //integer types: parse as decimal and range-check through Convert
                decimal d;
                if (!decimal.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out d)) return false;
                result = Convert.ChangeType(d, t, CultureInfo.InvariantCulture); //throws when out of range
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void ApplyField(PropertyInfo prop, object value, TextBox tb)
        {
            if (extPopulating || (extCurrent == null) || (extBoxed == null)) return;

            if (tb != null)
            {
                object parsed;
                if (!TextToField(prop.PropertyType, tb.Text, out parsed)) return; //keep the old value until the text is valid
                value = parsed;
            }

            lock (SyncRoot)
            {
                var cur = prop.GetValue(extBoxed);
                if (Equals(cur, value)) return;
                prop.SetValue(extBoxed, value); //the boxed structure is modified in place
                extDataField.SetValue(extCurrent, extBoxed); //and copied back into the extension
            }
            Changed?.Invoke();

            int idx = extList.SelectedIndex;
            if ((idx >= 0) && (idx < extList.Items.Count))
            {
                extPopulating = true;
                extList.Items[idx] = ExtensionText(extCurrent); //the list text follows name changes
                extList.SelectedIndex = idx;
                extPopulating = false;
            }
        }
    }
}
