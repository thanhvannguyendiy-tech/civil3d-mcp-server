using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcadEntity = Autodesk.AutoCAD.DatabaseServices.Entity;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace Civil3DMcpBridge
{
    internal static class DrawingHandlers
    {
        public static Document RequireActiveDocument()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                throw new InvalidOperationException("No active drawing is open in Civil 3D. Use c3d_open_drawing or c3d_new_drawing first.");
            }
            return doc;
        }

        public static Dictionary<string, object> GetStatus()
        {
            DocumentCollection dm = AcadApp.DocumentManager;
            Document activeDoc = dm.MdiActiveDocument;

            List<object> openDocs = new List<object>();
            foreach (Document d in dm)
            {
                openDocs.Add(new Dictionary<string, object>
                {
                    { "name", d.Name },
                    { "fileName", Path.GetFileName(d.Name) },
                    { "isActive", activeDoc != null && ReferenceEquals(d, activeDoc) },
                    { "isReadOnly", d.IsReadOnly },
                    { "isNamedDrawing", d.IsNamedDrawing }
                });
            }

            Dictionary<string, object> activeInfo = null;
            if (activeDoc != null)
            {
                string coordSys = "";
                string drawingUnits = "";
                double drawingScale = 0.0;
                try
                {
                    CivilDocument cdoc = CivilDocument.GetCivilDocument(activeDoc.Database);
                    if (cdoc != null && cdoc.Settings != null && cdoc.Settings.DrawingSettings != null && cdoc.Settings.DrawingSettings.UnitZoneSettings != null)
                    {
                        coordSys = cdoc.Settings.DrawingSettings.UnitZoneSettings.CoordinateSystemCode ?? "";
                        drawingUnits = cdoc.Settings.DrawingSettings.UnitZoneSettings.DrawingUnits.ToString();
                        drawingScale = cdoc.Settings.DrawingSettings.UnitZoneSettings.DrawingScale;
                    }
                }
                catch
                {
                }

                object cmdActive = null;
                object insUnits = null;
                object dbMod = null;
                try { cmdActive = AcadApp.GetSystemVariable("CMDACTIVE"); } catch { }
                try { insUnits = AcadApp.GetSystemVariable("INSUNITS"); } catch { }
                try { dbMod = AcadApp.GetSystemVariable("DBMOD"); } catch { }

                activeInfo = new Dictionary<string, object>
                {
                    { "name", activeDoc.Name },
                    { "fileName", Path.GetFileName(activeDoc.Name) },
                    { "isReadOnly", activeDoc.IsReadOnly },
                    { "isNamedDrawing", activeDoc.IsNamedDrawing },
                    { "commandInProgress", activeDoc.CommandInProgress ?? "" },
                    { "cmdActive", cmdActive },
                    { "insUnits", insUnits },
                    { "hasUnsavedChanges", dbMod != null && Convert.ToInt32(dbMod) != 0 },
                    { "coordinateSystemCode", coordSys },
                    { "civilDrawingUnits", drawingUnits },
                    { "civilDrawingScale", JsonHelper.SafeDouble(drawingScale) }
                };
            }

            return new Dictionary<string, object>
            {
                { "connected", true },
                { "bridgeVersion", BridgePlugin.BridgeVersion },
                { "port", BridgePlugin.Port },
                { "requestCount", BridgePlugin.RequestCount },
                { "acadVersion", AcadApp.Version != null ? AcadApp.Version.ToString() : "" },
                { "product", "Autodesk Civil 3D 2022" },
                { "openDocumentsCount", openDocs.Count },
                { "openDocuments", openDocs },
                { "activeDocument", activeInfo }
            };
        }

        public static Dictionary<string, object> OpenDrawing(Dictionary<string, object> p)
        {
            string filePath = JsonHelper.RequireString(p, "filePath");
            bool readOnly = JsonHelper.GetBool(p, "readOnly", false);

            string fullPath = Path.GetFullPath(filePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Drawing file not found: " + fullPath, fullPath);
            }

            DocumentCollection dm = AcadApp.DocumentManager;
            foreach (Document existing in dm)
            {
                if (string.Equals(Path.GetFullPath(existing.Name), fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    dm.MdiActiveDocument = existing;
                    return new Dictionary<string, object>
                    {
                        { "opened", true },
                        { "alreadyOpen", true },
                        { "name", existing.Name },
                        { "isReadOnly", existing.IsReadOnly }
                    };
                }
            }

            Document doc = DocumentCollectionExtension.Open(dm, fullPath, readOnly);
            dm.MdiActiveDocument = doc;
            if (doc != null && doc.Database != null)
            {
                HostApplicationServices.WorkingDatabase = doc.Database;
            }
            return new Dictionary<string, object>
            {
                { "opened", true },
                { "alreadyOpen", false },
                { "name", doc.Name },
                { "isReadOnly", doc.IsReadOnly }
            };
        }

        public static Dictionary<string, object> NewDrawing(Dictionary<string, object> p)
        {
            string templatePath = JsonHelper.GetString(p, "templatePath", "");
            if (string.IsNullOrWhiteSpace(templatePath))
            {
                string[] defaultCandidates = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Autodesk\C3D 2022\enu\Template\_Autodesk Civil 3D (Metric) NCS.dwt"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Autodesk\C3D 2022\enu\Template\_AutoCAD Civil 3D (Metric) NCS.dwt"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Autodesk\C3D 2022\enu\Template\acadiso.dwt"),
                    "acadiso.dwt"
                };
                foreach (string candidate in defaultCandidates)
                {
                    if (File.Exists(candidate))
                    {
                        templatePath = candidate;
                        break;
                    }
                }
                if (string.IsNullOrWhiteSpace(templatePath))
                {
                    templatePath = "acadiso.dwt";
                }
            }

            DocumentCollection dm = AcadApp.DocumentManager;
            Document doc = DocumentCollectionExtension.Add(dm, templatePath);
            dm.MdiActiveDocument = doc;
            if (doc != null && doc.Database != null)
            {
                HostApplicationServices.WorkingDatabase = doc.Database;
            }
            return new Dictionary<string, object>
            {
                { "created", true },
                { "name", doc.Name },
                { "templateUsed", templatePath }
            };
        }

        public static Dictionary<string, object> SaveDrawing(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            string saveAsPath = JsonHelper.GetString(p, "filePath", "");

            string targetPath;
            if (!string.IsNullOrWhiteSpace(saveAsPath))
            {
                targetPath = Path.GetFullPath(saveAsPath);
                string dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            else
            {
                if (!doc.IsNamedDrawing)
                {
                    throw new InvalidOperationException("Current drawing has not been saved yet. Provide 'filePath' to save it.");
                }
                targetPath = doc.Name;
            }

            using (DocumentLock dl = doc.LockDocument())
            {
                doc.Database.SaveAs(targetPath, DwgVersion.Current);
            }

            return new Dictionary<string, object>
            {
                { "saved", true },
                { "filePath", targetPath }
            };
        }

        public static Dictionary<string, object> GetDrawingSummary()
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            Dictionary<string, int> entityCounts = new Dictionary<string, int>();
            int totalEntities = 0;
            int layerCount = 0;
            int blockCount = 0;

            List<string> pointGroupNames = new List<string>();
            List<string> surfaceNames = new List<string>();
            List<string> alignmentNames = new List<string>();
            List<string> corridorNames = new List<string>();
            List<string> pipeNetworkNames = new List<string>();
            List<object> siteSummaries = new List<object>();
            int cogoPointCount = 0;
            int sitelessFeatureLineCount = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                foreach (ObjectId btrId in bt)
                {
                    BlockTableRecord btr = (BlockTableRecord)tr.GetObject(btrId, OpenMode.ForRead);
                    if (!btr.IsLayout && !btr.IsAnonymous)
                    {
                        blockCount++;
                    }
                }

                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId entId in ms)
                {
                    if (entId.IsErased) continue;
                    totalEntities++;
                    string typeName = entId.ObjectClass != null ? entId.ObjectClass.Name : "Unknown";
                    int prev;
                    entityCounts.TryGetValue(typeName, out prev);
                    entityCounts[typeName] = prev + 1;
                }

                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId lid in lt)
                {
                    if (!lid.IsErased) layerCount++;
                }

                if (cdoc != null)
                {
                    try { cogoPointCount = cdoc.GetAllPointIds().Count; } catch { }

                    try
                    {
                        foreach (ObjectId pgId in cdoc.PointGroups)
                        {
                            PointGroup pg = tr.GetObject(pgId, OpenMode.ForRead) as PointGroup;
                            if (pg != null) pointGroupNames.Add(pg.Name);
                        }
                    }
                    catch { }

                    try
                    {
                        foreach (ObjectId surfId in cdoc.GetSurfaceIds())
                        {
                            CivilSurface s = tr.GetObject(surfId, OpenMode.ForRead) as CivilSurface;
                            if (s != null) surfaceNames.Add(s.Name);
                        }
                    }
                    catch { }

                    try
                    {
                        foreach (ObjectId alignId in cdoc.GetAlignmentIds())
                        {
                            Alignment a = tr.GetObject(alignId, OpenMode.ForRead) as Alignment;
                            if (a != null) alignmentNames.Add(a.Name);
                        }
                    }
                    catch { }

                    try
                    {
                        foreach (ObjectId corId in cdoc.CorridorCollection)
                        {
                            Corridor c = tr.GetObject(corId, OpenMode.ForRead) as Corridor;
                            if (c != null) corridorNames.Add(c.Name);
                        }
                    }
                    catch { }

                    try
                    {
                        foreach (ObjectId netId in cdoc.GetPipeNetworkIds())
                        {
                            Network n = tr.GetObject(netId, OpenMode.ForRead) as Network;
                            if (n != null) pipeNetworkNames.Add(n.Name);
                        }
                    }
                    catch { }

                    try { sitelessFeatureLineCount = cdoc.GetSitelessFeatureLineIds().Count; } catch { }

                    try
                    {
                        foreach (ObjectId siteId in cdoc.GetSiteIds())
                        {
                            Site site = tr.GetObject(siteId, OpenMode.ForRead) as Site;
                            if (site != null)
                            {
                                siteSummaries.Add(new Dictionary<string, object>
                                {
                                    { "name", site.Name },
                                    { "alignments", site.GetAlignmentIds().Count },
                                    { "featureLines", site.GetFeatureLineIds().Count },
                                    { "parcels", site.GetParcelIds().Count }
                                });
                            }
                        }
                    }
                    catch { }
                }

                tr.Commit();
            }

            Dictionary<string, object> countsObj = new Dictionary<string, object>();
            foreach (KeyValuePair<string, int> kv in entityCounts)
            {
                countsObj[kv.Key] = kv.Value;
            }

            return new Dictionary<string, object>
            {
                { "drawingName", doc.Name },
                { "totalModelSpaceEntities", totalEntities },
                { "entityCountsByClass", countsObj },
                { "layerCount", layerCount },
                { "blockDefinitionCount", blockCount },
                { "civil3d", new Dictionary<string, object>
                    {
                        { "cogoPointCount", cogoPointCount },
                        { "pointGroups", pointGroupNames },
                        { "surfaces", surfaceNames },
                        { "alignments", alignmentNames },
                        { "corridors", corridorNames },
                        { "pipeNetworks", pipeNetworkNames },
                        { "sitelessFeatureLineCount", sitelessFeatureLineCount },
                        { "sites", siteSummaries }
                    }
                }
            };
        }

        public static Dictionary<string, object> Zoom(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            Editor ed = doc.Editor;
            string mode = JsonHelper.GetString(p, "mode", "extents").Trim().ToLowerInvariant();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            using (ViewTableRecord view = ed.GetCurrentView())
            {
                Matrix3d wcsToDcs = GetWcsToDcsMatrix(view);
                double minX, minY, maxX, maxY;

                if (mode == "window")
                {
                    Point3d p1 = new Point3d(JsonHelper.GetDouble(p, "minX", 0), JsonHelper.GetDouble(p, "minY", 0), 0).TransformBy(wcsToDcs);
                    Point3d p2 = new Point3d(JsonHelper.GetDouble(p, "maxX", 100), JsonHelper.GetDouble(p, "maxY", 100), 0).TransformBy(wcsToDcs);
                    minX = Math.Min(p1.X, p2.X);
                    minY = Math.Min(p1.Y, p2.Y);
                    maxX = Math.Max(p1.X, p2.X);
                    maxY = Math.Max(p1.Y, p2.Y);
                }
                else if (mode == "center")
                {
                    double cx = JsonHelper.GetDouble(p, "x", 0);
                    double cy = JsonHelper.GetDouble(p, "y", 0);
                    double height = JsonHelper.GetDouble(p, "height", 100);
                    if (height <= 0) height = 100;
                    double aspect = view.Height > 1e-6 ? (view.Width / view.Height) : 1.6;
                    Point3d cDcs = new Point3d(cx, cy, 0).TransformBy(wcsToDcs);
                    view.CenterPoint = new Point2d(cDcs.X, cDcs.Y);
                    view.Height = height;
                    view.Width = height * aspect;
                    ed.SetCurrentView(view);
                    ed.UpdateScreen();
                    tr.Commit();
                    return new Dictionary<string, object>
                    {
                        { "zoomed", true },
                        { "mode", "center" },
                        { "center", new Dictionary<string, object> { { "x", cx }, { "y", cy } } },
                        { "height", height }
                    };
                }
                else if (mode == "entity")
                {
                    string handle = JsonHelper.RequireString(p, "handle");
                    ObjectId entId;
                    if (!JsonHelper.TryParseHandle(db, handle, out entId))
                    {
                        throw new ArgumentException("Entity handle not found: " + handle);
                    }
                    AcadEntity ent = tr.GetObject(entId, OpenMode.ForRead) as AcadEntity;
                    if (ent == null)
                    {
                        throw new ArgumentException("Handle does not refer to a drawable entity: " + handle);
                    }
                    Extents3d ext = ent.GeometricExtents;
                    Point3d p1 = ext.MinPoint.TransformBy(wcsToDcs);
                    Point3d p2 = ext.MaxPoint.TransformBy(wcsToDcs);
                    minX = Math.Min(p1.X, p2.X);
                    minY = Math.Min(p1.Y, p2.Y);
                    maxX = Math.Max(p1.X, p2.X);
                    maxY = Math.Max(p1.Y, p2.Y);
                }
                else
                {
                    db.UpdateExt(true);
                    Extents3d ext;
                    bool hasExt = false;
                    if (db.Extmin.X <= db.Extmax.X && db.Extmin.Y <= db.Extmax.Y && db.Extmin.X > -1e19 && db.Extmax.X < 1e19)
                    {
                        ext = new Extents3d(db.Extmin, db.Extmax);
                        hasExt = true;
                    }
                    else
                    {
                        ext = new Extents3d();
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        foreach (ObjectId id in ms)
                        {
                            try
                            {
                                AcadEntity ent = tr.GetObject(id, OpenMode.ForRead) as AcadEntity;
                                if (ent != null)
                                {
                                    ext.AddExtents(ent.GeometricExtents);
                                    hasExt = true;
                                }
                            }
                            catch { }
                        }
                    }

                    if (!hasExt)
                    {
                        tr.Commit();
                        return new Dictionary<string, object> { { "zoomed", false }, { "reason", "ModelSpace is empty." } };
                    }
                    Point3d p1 = ext.MinPoint.TransformBy(wcsToDcs);
                    Point3d p2 = ext.MaxPoint.TransformBy(wcsToDcs);
                    minX = Math.Min(p1.X, p2.X);
                    minY = Math.Min(p1.Y, p2.Y);
                    maxX = Math.Max(p1.X, p2.X);
                    maxY = Math.Max(p1.Y, p2.Y);
                }

                double w = Math.Max(maxX - minX, 1.0);
                double h = Math.Max(maxY - minY, 1.0);
                double margin = JsonHelper.GetDouble(p, "marginFactor", 1.15);
                if (margin < 1.0) margin = 1.0;

                double aspectRatio = view.Height > 1e-6 ? (view.Width / view.Height) : 1.6;
                double newW = w * margin;
                double newH = h * margin;
                if (newW / newH > aspectRatio)
                {
                    newH = newW / aspectRatio;
                }
                else
                {
                    newW = newH * aspectRatio;
                }

                view.CenterPoint = new Point2d((minX + maxX) * 0.5, (minY + maxY) * 0.5);
                view.Width = newW;
                view.Height = newH;
                ed.SetCurrentView(view);
                ed.UpdateScreen();
                tr.Commit();

                return new Dictionary<string, object>
                {
                    { "zoomed", true },
                    { "mode", mode },
                    { "boundsDcs", new Dictionary<string, object>
                        {
                            { "minX", JsonHelper.SafeDouble(minX) },
                            { "minY", JsonHelper.SafeDouble(minY) },
                            { "maxX", JsonHelper.SafeDouble(maxX) },
                            { "maxY", JsonHelper.SafeDouble(maxY) }
                        }
                    }
                };
            }
        }

        private static Matrix3d GetWcsToDcsMatrix(ViewTableRecord view)
        {
            Matrix3d dcsToWcs = Matrix3d.PlaneToWorld(view.ViewDirection);
            dcsToWcs = Matrix3d.Displacement(view.Target - Point3d.Origin) * dcsToWcs;
            dcsToWcs = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target) * dcsToWcs;
            return dcsToWcs.Inverse();
        }

        public static Dictionary<string, object> ListLayers(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            bool includeCounts = JsonHelper.GetBool(p, "includeCounts", false);

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<object> layers = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                if (includeCounts)
                {
                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId entId in ms)
                    {
                        AcadEntity ent = tr.GetObject(entId, OpenMode.ForRead) as AcadEntity;
                        if (ent != null)
                        {
                            int c;
                            counts.TryGetValue(ent.Layer, out c);
                            counts[ent.Layer] = c + 1;
                        }
                    }
                }

                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                ObjectId currentLayerId = db.Clayer;

                foreach (ObjectId lid in lt)
                {
                    LayerTableRecord ltr = tr.GetObject(lid, OpenMode.ForRead) as LayerTableRecord;
                    if (ltr == null) continue;
                    Dictionary<string, object> item = new Dictionary<string, object>
                    {
                        { "name", ltr.Name },
                        { "colorIndex", ltr.Color != null ? (int)ltr.Color.ColorIndex : 7 },
                        { "isOff", ltr.IsOff },
                        { "isFrozen", ltr.IsFrozen },
                        { "isLocked", ltr.IsLocked },
                        { "isPlottable", ltr.IsPlottable },
                        { "isCurrent", lid == currentLayerId }
                    };
                    if (includeCounts)
                    {
                        int c;
                        counts.TryGetValue(ltr.Name, out c);
                        item["modelSpaceEntityCount"] = c;
                    }
                    layers.Add(item);
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", layers.Count },
                { "layers", layers }
            };
        }

        public static ObjectId EnsureLayer(Database db, Transaction tr, string layerName, int colorIndex)
        {
            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(layerName))
            {
                return lt[layerName];
            }
            lt.UpgradeOpen();
            LayerTableRecord ltr = new LayerTableRecord();
            ltr.Name = layerName;
            if (colorIndex >= 1 && colorIndex <= 255)
            {
                ltr.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(ColorMethod.ByAci, (short)colorIndex);
            }
            ObjectId newId = lt.Add(ltr);
            tr.AddNewlyCreatedDBObject(ltr, true);
            return newId;
        }

        public static Dictionary<string, object> CreateOrUpdateLayer(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            string name = JsonHelper.RequireString(p, "name");
            bool created = false;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                LayerTableRecord ltr;
                ObjectId layerId;
                if (lt.Has(name))
                {
                    layerId = lt[name];
                    ltr = (LayerTableRecord)tr.GetObject(layerId, OpenMode.ForWrite);
                }
                else
                {
                    lt.UpgradeOpen();
                    ltr = new LayerTableRecord();
                    ltr.Name = name;
                    layerId = lt.Add(ltr);
                    tr.AddNewlyCreatedDBObject(ltr, true);
                    created = true;
                }

                if (p.ContainsKey("colorIndex") && p["colorIndex"] != null)
                {
                    int aci = JsonHelper.GetInt(p, "colorIndex", 7);
                    if (aci >= 1 && aci <= 255)
                    {
                        ltr.Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(ColorMethod.ByAci, (short)aci);
                    }
                }
                if (p.ContainsKey("isOff") && p["isOff"] != null)
                {
                    ltr.IsOff = JsonHelper.GetBool(p, "isOff", false);
                }
                if (p.ContainsKey("isLocked") && p["isLocked"] != null)
                {
                    ltr.IsLocked = JsonHelper.GetBool(p, "isLocked", false);
                }
                if (p.ContainsKey("isFrozen") && p["isFrozen"] != null && layerId != db.Clayer)
                {
                    ltr.IsFrozen = JsonHelper.GetBool(p, "isFrozen", false);
                }
                if (JsonHelper.GetBool(p, "setCurrent", false))
                {
                    if (ltr.IsFrozen) ltr.IsFrozen = false;
                    db.Clayer = layerId;
                }

                tr.Commit();
                doc.Editor.UpdateScreen();

                return new Dictionary<string, object>
                {
                    { "name", ltr.Name },
                    { "created", created },
                    { "colorIndex", (int)ltr.Color.ColorIndex },
                    { "isOff", ltr.IsOff },
                    { "isFrozen", ltr.IsFrozen },
                    { "isLocked", ltr.IsLocked },
                    { "isCurrent", db.Clayer == layerId }
                };
            }
        }

        public static Dictionary<string, object> DescribeEntity(AcadEntity ent, Transaction tr)
        {
            Dictionary<string, object> info = new Dictionary<string, object>
            {
                { "handle", ent.Handle.ToString() },
                { "type", ent.GetType().Name },
                { "dxfName", ent.GetRXClass() != null ? ent.GetRXClass().DxfName : "" },
                { "layer", ent.Layer },
                { "colorIndex", ent.ColorIndex }
            };

            Line line = ent as Line;
            if (line != null)
            {
                info["start"] = JsonHelper.PointToDict(line.StartPoint);
                info["end"] = JsonHelper.PointToDict(line.EndPoint);
                info["length"] = JsonHelper.SafeDouble(line.Length);
                return info;
            }

            Polyline pl = ent as Polyline;
            if (pl != null)
            {
                info["closed"] = pl.Closed;
                info["elevation"] = JsonHelper.SafeDouble(pl.Elevation);
                info["length"] = JsonHelper.SafeDouble(pl.Length);
                try { info["area"] = JsonHelper.SafeDouble(pl.Area); } catch { }
                info["vertexCount"] = pl.NumberOfVertices;
                List<object> verts = new List<object>();
                int maxVerts = Math.Min(pl.NumberOfVertices, 100);
                for (int i = 0; i < maxVerts; i++)
                {
                    Point3d pt = pl.GetPoint3dAt(i);
                    verts.Add(new Dictionary<string, object>
                    {
                        { "x", JsonHelper.SafeDouble(pt.X) },
                        { "y", JsonHelper.SafeDouble(pt.Y) },
                        { "z", JsonHelper.SafeDouble(pt.Z) },
                        { "bulge", JsonHelper.SafeDouble(pl.GetBulgeAt(i)) }
                    });
                }
                info["vertices"] = verts;
                if (pl.NumberOfVertices > maxVerts) info["verticesTruncated"] = true;
                return info;
            }

            Polyline3d pl3 = ent as Polyline3d;
            if (pl3 != null)
            {
                info["closed"] = pl3.Closed;
                try { info["length"] = JsonHelper.SafeDouble(pl3.Length); } catch { }
                List<object> verts = new List<object>();
                int count = 0;
                foreach (ObjectId vId in pl3)
                {
                    PolylineVertex3d v = tr.GetObject(vId, OpenMode.ForRead) as PolylineVertex3d;
                    if (v != null)
                    {
                        count++;
                        if (verts.Count < 100) verts.Add(JsonHelper.PointToDict(v.Position));
                    }
                }
                info["vertexCount"] = count;
                info["vertices"] = verts;
                if (count > 100) info["verticesTruncated"] = true;
                return info;
            }

            Circle circle = ent as Circle;
            if (circle != null)
            {
                info["center"] = JsonHelper.PointToDict(circle.Center);
                info["radius"] = JsonHelper.SafeDouble(circle.Radius);
                info["area"] = JsonHelper.SafeDouble(circle.Area);
                return info;
            }

            Arc arc = ent as Arc;
            if (arc != null)
            {
                info["center"] = JsonHelper.PointToDict(arc.Center);
                info["radius"] = JsonHelper.SafeDouble(arc.Radius);
                info["startAngleDeg"] = JsonHelper.SafeDouble(arc.StartAngle * 180.0 / Math.PI);
                info["endAngleDeg"] = JsonHelper.SafeDouble(arc.EndAngle * 180.0 / Math.PI);
                info["length"] = JsonHelper.SafeDouble(arc.Length);
                return info;
            }

            DBPoint ptEnt = ent as DBPoint;
            if (ptEnt != null)
            {
                info["position"] = JsonHelper.PointToDict(ptEnt.Position);
                return info;
            }

            DBText text = ent as DBText;
            if (text != null)
            {
                info["content"] = text.TextString;
                info["position"] = JsonHelper.PointToDict(text.Position);
                info["height"] = JsonHelper.SafeDouble(text.Height);
                info["rotationDeg"] = JsonHelper.SafeDouble(text.Rotation * 180.0 / Math.PI);
                return info;
            }

            MText mtext = ent as MText;
            if (mtext != null)
            {
                info["content"] = mtext.Text;
                info["rawContents"] = mtext.Contents;
                info["position"] = JsonHelper.PointToDict(mtext.Location);
                info["height"] = JsonHelper.SafeDouble(mtext.TextHeight);
                info["rotationDeg"] = JsonHelper.SafeDouble(mtext.Rotation * 180.0 / Math.PI);
                return info;
            }

            BlockReference br = ent as BlockReference;
            if (br != null)
            {
                string blkName = br.Name;
                try
                {
                    if (br.IsDynamicBlock && !br.DynamicBlockTableRecord.IsNull)
                    {
                        BlockTableRecord dynBtr = tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                        if (dynBtr != null) blkName = dynBtr.Name;
                    }
                }
                catch { }
                info["blockName"] = blkName;
                info["position"] = JsonHelper.PointToDict(br.Position);
                info["rotationDeg"] = JsonHelper.SafeDouble(br.Rotation * 180.0 / Math.PI);
                info["scale"] = new Dictionary<string, object>
                {
                    { "x", JsonHelper.SafeDouble(br.ScaleFactors.X) },
                    { "y", JsonHelper.SafeDouble(br.ScaleFactors.Y) },
                    { "z", JsonHelper.SafeDouble(br.ScaleFactors.Z) }
                };
                return info;
            }

            CogoPoint cp = ent as CogoPoint;
            if (cp != null)
            {
                info["pointNumber"] = cp.PointNumber;
                info["pointName"] = cp.PointName ?? "";
                info["rawDescription"] = cp.RawDescription ?? "";
                info["fullDescription"] = cp.FullDescription ?? "";
                info["location"] = JsonHelper.PointToDict(cp.Location);
                return info;
            }

            Alignment align = ent as Alignment;
            if (align != null)
            {
                info["name"] = align.Name;
                info["startingStation"] = JsonHelper.SafeDouble(align.StartingStation);
                info["endingStation"] = JsonHelper.SafeDouble(align.EndingStation);
                info["length"] = JsonHelper.SafeDouble(align.Length);
                return info;
            }

            CivilSurface surf = ent as CivilSurface;
            if (surf != null)
            {
                info["name"] = surf.Name;
                info["description"] = surf.Description ?? "";
                return info;
            }

            FeatureLine fl = ent as FeatureLine;
            if (fl != null)
            {
                info["name"] = fl.Name ?? "";
                info["length2D"] = JsonHelper.SafeDouble(fl.Length2D);
                info["length3D"] = JsonHelper.SafeDouble(fl.Length3D);
                info["minElevation"] = JsonHelper.SafeDouble(fl.MinElevation);
                info["maxElevation"] = JsonHelper.SafeDouble(fl.MaxElevation);
                return info;
            }

            try
            {
                Extents3d ext = ent.GeometricExtents;
                info["extents"] = new Dictionary<string, object>
                {
                    { "min", JsonHelper.PointToDict(ext.MinPoint) },
                    { "max", JsonHelper.PointToDict(ext.MaxPoint) }
                };
            }
            catch { }

            return info;
        }

        public static Dictionary<string, object> QueryEntities(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;

            List<string> typeFilter = JsonHelper.GetStringList(p, "entityTypes");
            HashSet<string> typeSet = null;
            if (typeFilter != null && typeFilter.Count > 0)
            {
                typeSet = new HashSet<string>(typeFilter, StringComparer.OrdinalIgnoreCase);
            }
            string layerFilter = JsonHelper.GetString(p, "layer", null);
            string textContains = JsonHelper.GetString(p, "textContains", null);
            Dictionary<string, object> bounds = JsonHelper.GetDict(p, "bounds");
            int offset = Math.Max(0, JsonHelper.GetInt(p, "offset", 0));
            int limit = Math.Min(2000, Math.Max(1, JsonHelper.GetInt(p, "limit", 200)));

            double bMinX = 0, bMinY = 0, bMaxX = 0, bMaxY = 0;
            bool hasBounds = bounds != null;
            if (hasBounds)
            {
                bMinX = JsonHelper.GetDouble(bounds, "minX", double.MinValue);
                bMinY = JsonHelper.GetDouble(bounds, "minY", double.MinValue);
                bMaxX = JsonHelper.GetDouble(bounds, "maxX", double.MaxValue);
                bMaxY = JsonHelper.GetDouble(bounds, "maxY", double.MaxValue);
            }

            List<object> matched = new List<object>();
            int totalMatched = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);

                foreach (ObjectId entId in ms)
                {
                    if (entId.IsErased) continue;
                    AcadEntity ent = tr.GetObject(entId, OpenMode.ForRead) as AcadEntity;
                    if (ent == null) continue;

                    if (typeSet != null)
                    {
                        string clsName = ent.GetType().Name;
                        string dxfName = ent.GetRXClass() != null ? ent.GetRXClass().DxfName : "";
                        if (!typeSet.Contains(clsName) && !typeSet.Contains(dxfName))
                        {
                            continue;
                        }
                    }

                    if (!string.IsNullOrEmpty(layerFilter) && !string.Equals(ent.Layer, layerFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(textContains))
                    {
                        string txt = null;
                        DBText t1 = ent as DBText;
                        MText t2 = ent as MText;
                        if (t1 != null) txt = t1.TextString;
                        else if (t2 != null) txt = t2.Text;
                        if (txt == null || txt.IndexOf(textContains, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }
                    }

                    if (hasBounds)
                    {
                        try
                        {
                            Extents3d ext = ent.GeometricExtents;
                            if (ext.MaxPoint.X < bMinX || ext.MinPoint.X > bMaxX || ext.MaxPoint.Y < bMinY || ext.MinPoint.Y > bMaxY)
                            {
                                continue;
                            }
                        }
                        catch
                        {
                            continue;
                        }
                    }

                    totalMatched++;
                    if (totalMatched <= offset) continue;
                    if (matched.Count < limit)
                    {
                        matched.Add(DescribeEntity(ent, tr));
                    }
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "totalMatched", totalMatched },
                { "offset", offset },
                { "returnedCount", matched.Count },
                { "entities", matched }
            };
        }

        public static Dictionary<string, object> GetSelection(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            Editor ed = doc.Editor;
            int limit = Math.Min(1000, Math.Max(1, JsonHelper.GetInt(p, "limit", 200)));

            PromptSelectionResult selRes = ed.SelectImplied();
            List<object> items = new List<object>();
            int total = 0;

            if (selRes.Status == PromptStatus.OK && selRes.Value != null)
            {
                ObjectId[] ids = selRes.Value.GetObjectIds();
                total = ids.Length;
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    int take = Math.Min(ids.Length, limit);
                    for (int i = 0; i < take; i++)
                    {
                        AcadEntity ent = tr.GetObject(ids[i], OpenMode.ForRead) as AcadEntity;
                        if (ent != null)
                        {
                            items.Add(DescribeEntity(ent, tr));
                        }
                    }
                    tr.Commit();
                }
            }

            return new Dictionary<string, object>
            {
                { "selectedCount", total },
                { "returnedCount", items.Count },
                { "entities", items }
            };
        }

        public static Dictionary<string, object> DrawEntities(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            List<object> specs = JsonHelper.GetList(p, "entities");
            if (specs == null || specs.Count == 0)
            {
                throw new ArgumentException("Parameter 'entities' must be a non-empty array.");
            }
            bool autoCreateLayers = JsonHelper.GetBool(p, "autoCreateLayers", true);
            string defaultLayer = JsonHelper.GetString(p, "defaultLayer", null);

            List<object> created = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                for (int i = 0; i < specs.Count; i++)
                {
                    Dictionary<string, object> spec = specs[i] as Dictionary<string, object>;
                    if (spec == null)
                    {
                        throw new ArgumentException(string.Format("Entity at index {0} must be an object.", i));
                    }

                    string kind = JsonHelper.RequireString(spec, "type").Trim().ToLowerInvariant();
                    string layer = JsonHelper.GetString(spec, "layer", defaultLayer);
                    int? colorIndex = spec.ContainsKey("colorIndex") && spec["colorIndex"] != null
                        ? (int?)JsonHelper.GetInt(spec, "colorIndex", 256)
                        : null;

                    ObjectId targetLayerId = ObjectId.Null;
                    if (!string.IsNullOrWhiteSpace(layer))
                    {
                        if (autoCreateLayers)
                        {
                            targetLayerId = EnsureLayer(db, tr, layer, colorIndex.HasValue ? colorIndex.Value : 7);
                        }
                        else
                        {
                            LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                            if (lt.Has(layer)) targetLayerId = lt[layer];
                        }
                    }

                    AcadEntity ent = null;
                    if (kind == "line")
                    {
                        Point3d start = JsonHelper.ParsePoint3d(spec["start"], 0.0);
                        Point3d end = JsonHelper.ParsePoint3d(spec["end"], 0.0);
                        ent = new Line(start, end);
                    }
                    else if (kind == "polyline" || kind == "lwpolyline")
                    {
                        List<object> pts = JsonHelper.GetList(spec, "points");
                        if (pts == null || pts.Count < 2) throw new ArgumentException("Polyline requires at least 2 points.");
                        Polyline pl = new Polyline();
                        pl.Elevation = JsonHelper.GetDouble(spec, "elevation", 0.0);
                        double globalWidth = JsonHelper.GetDouble(spec, "width", 0.0);
                        for (int vi = 0; vi < pts.Count; vi++)
                        {
                            Point2d pt2 = JsonHelper.ParsePoint2d(pts[vi]);
                            double bulge = 0.0;
                            Dictionary<string, object> ptDict = pts[vi] as Dictionary<string, object>;
                            if (ptDict != null) bulge = JsonHelper.GetDouble(ptDict, "bulge", 0.0);
                            pl.AddVertexAt(vi, pt2, bulge, globalWidth, globalWidth);
                        }
                        pl.Closed = JsonHelper.GetBool(spec, "closed", false);
                        ent = pl;
                    }
                    else if (kind == "polyline3d" || kind == "3dpolyline")
                    {
                        List<object> pts = JsonHelper.GetList(spec, "points");
                        if (pts == null || pts.Count < 2) throw new ArgumentException("Polyline3d requires at least 2 points.");
                        Point3dCollection p3c = new Point3dCollection();
                        foreach (object item in pts)
                        {
                            p3c.Add(JsonHelper.ParsePoint3d(item, 0.0));
                        }
                        Polyline3d pl3 = new Polyline3d(Poly3dType.SimplePoly, p3c, JsonHelper.GetBool(spec, "closed", false));
                        ent = pl3;
                    }
                    else if (kind == "circle")
                    {
                        Point3d center = JsonHelper.ParsePoint3d(spec["center"], 0.0);
                        double radius = JsonHelper.GetDouble(spec, "radius", 1.0);
                        ent = new Circle(center, Vector3d.ZAxis, radius);
                    }
                    else if (kind == "arc")
                    {
                        Point3d center = JsonHelper.ParsePoint3d(spec["center"], 0.0);
                        double radius = JsonHelper.GetDouble(spec, "radius", 1.0);
                        double startDeg = JsonHelper.GetDouble(spec, "startAngleDeg", 0.0);
                        double endDeg = JsonHelper.GetDouble(spec, "endAngleDeg", 90.0);
                        ent = new Arc(center, radius, startDeg * Math.PI / 180.0, endDeg * Math.PI / 180.0);
                    }
                    else if (kind == "point")
                    {
                        Point3d pos = JsonHelper.ParsePoint3d(spec["position"], 0.0);
                        ent = new DBPoint(pos);
                    }
                    else if (kind == "text")
                    {
                        Point3d pos = JsonHelper.ParsePoint3d(spec["position"], 0.0);
                        string content = JsonHelper.RequireString(spec, "content");
                        DBText txt = new DBText();
                        txt.Position = pos;
                        txt.TextString = content;
                        txt.Height = JsonHelper.GetDouble(spec, "height", 2.5);
                        txt.Rotation = JsonHelper.GetDouble(spec, "rotationDeg", 0.0) * Math.PI / 180.0;
                        ent = txt;
                    }
                    else if (kind == "mtext")
                    {
                        Point3d pos = JsonHelper.ParsePoint3d(spec["position"], 0.0);
                        string content = JsonHelper.RequireString(spec, "content");
                        MText mt = new MText();
                        mt.Location = pos;
                        mt.Contents = content;
                        mt.TextHeight = JsonHelper.GetDouble(spec, "height", 2.5);
                        mt.Rotation = JsonHelper.GetDouble(spec, "rotationDeg", 0.0) * Math.PI / 180.0;
                        double width = JsonHelper.GetDouble(spec, "width", 0.0);
                        if (width > 0) mt.Width = width;
                        ent = mt;
                    }
                    else if (kind == "block_insert")
                    {
                        string blockName = JsonHelper.RequireString(spec, "blockName");
                        if (!bt.Has(blockName))
                        {
                            throw new ArgumentException("Block definition not found: " + blockName);
                        }
                        Point3d pos = JsonHelper.ParsePoint3d(spec["position"], 0.0);
                        BlockReference br = new BlockReference(pos, bt[blockName]);
                        double scale = JsonHelper.GetDouble(spec, "scale", 1.0);
                        double sx = JsonHelper.GetDouble(spec, "scaleX", scale);
                        double sy = JsonHelper.GetDouble(spec, "scaleY", scale);
                        double sz = JsonHelper.GetDouble(spec, "scaleZ", scale);
                        br.ScaleFactors = new Scale3d(sx, sy, sz);
                        br.Rotation = JsonHelper.GetDouble(spec, "rotationDeg", 0.0) * Math.PI / 180.0;
                        ent = br;
                    }
                    else
                    {
                        throw new ArgumentException("Unsupported entity type: " + kind);
                    }

                    ent.SetDatabaseDefaults(db);
                    ObjectId newId = ms.AppendEntity(ent);
                    tr.AddNewlyCreatedDBObject(ent, true);

                    if (!targetLayerId.IsNull)
                    {
                        ent.LayerId = targetLayerId;
                    }
                    if (colorIndex.HasValue && colorIndex.Value >= 0 && colorIndex.Value <= 256)
                    {
                        ent.ColorIndex = colorIndex.Value;
                    }

                    created.Add(new Dictionary<string, object>
                    {
                        { "index", i },
                        { "type", ent.GetType().Name },
                        { "handle", ent.Handle.ToString() },
                        { "layer", ent.Layer }
                    });
                }

                tr.Commit();
                doc.Editor.UpdateScreen();
            }

            return new Dictionary<string, object>
            {
                { "createdCount", created.Count },
                { "created", created }
            };
        }

        public static Dictionary<string, object> ModifyEntities(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            Database db = doc.Database;
            List<string> handles = JsonHelper.GetStringList(p, "handles");
            if (handles == null || handles.Count == 0)
            {
                throw new ArgumentException("Parameter 'handles' must be a non-empty array of hex handle strings.");
            }

            bool deleteFlag = JsonHelper.GetBool(p, "delete", false);
            string targetLayer = JsonHelper.GetString(p, "layer", null);
            int? colorIndex = p.ContainsKey("colorIndex") && p["colorIndex"] != null ? (int?)JsonHelper.GetInt(p, "colorIndex", 256) : null;
            string newText = JsonHelper.GetString(p, "textContent", null);
            Dictionary<string, object> moveDict = JsonHelper.GetDict(p, "move");

            int modifiedCount = 0;
            List<string> notFound = new List<string>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                if (!string.IsNullOrWhiteSpace(targetLayer))
                {
                    EnsureLayer(db, tr, targetLayer, 7);
                }

                Matrix3d moveMatrix = Matrix3d.Identity;
                bool hasMove = false;
                if (moveDict != null)
                {
                    double dx = JsonHelper.GetDouble(moveDict, "dx", 0.0);
                    double dy = JsonHelper.GetDouble(moveDict, "dy", 0.0);
                    double dz = JsonHelper.GetDouble(moveDict, "dz", 0.0);
                    moveMatrix = Matrix3d.Displacement(new Vector3d(dx, dy, dz));
                    hasMove = true;
                }

                foreach (string h in handles)
                {
                    ObjectId id;
                    if (!JsonHelper.TryParseHandle(db, h, out id))
                    {
                        notFound.Add(h);
                        continue;
                    }
                    AcadEntity ent = tr.GetObject(id, OpenMode.ForWrite) as AcadEntity;
                    if (ent == null)
                    {
                        notFound.Add(h);
                        continue;
                    }

                    if (deleteFlag)
                    {
                        ent.Erase();
                        modifiedCount++;
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(targetLayer))
                    {
                        ent.Layer = targetLayer;
                    }
                    if (colorIndex.HasValue && colorIndex.Value >= 0 && colorIndex.Value <= 256)
                    {
                        ent.ColorIndex = colorIndex.Value;
                    }
                    if (hasMove)
                    {
                        ent.TransformBy(moveMatrix);
                    }
                    if (newText != null)
                    {
                        DBText dt = ent as DBText;
                        MText mt = ent as MText;
                        if (dt != null) dt.TextString = newText;
                        else if (mt != null) mt.Contents = newText;
                    }
                    modifiedCount++;
                }

                tr.Commit();
                doc.Editor.UpdateScreen();
            }

            return new Dictionary<string, object>
            {
                { "modifiedCount", modifiedCount },
                { "deleted", deleteFlag },
                { "notFound", notFound }
            };
        }

        public static Dictionary<string, object> SendCommand(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            string command = JsonHelper.RequireString(p, "command");
            bool echo = JsonHelper.GetBool(p, "echo", true);
            bool appendSpace = JsonHelper.GetBool(p, "appendNewline", true);
            string payload = appendSpace && !command.EndsWith(" ") && !command.EndsWith("\n") ? command + "\n" : command;

            doc.SendStringToExecute(payload, true, false, echo);
            return new Dictionary<string, object>
            {
                { "sent", true },
                { "command", payload }
            };
        }

        public static Dictionary<string, object> ExportViewImage(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            int width = Math.Min(3840, Math.Max(320, JsonHelper.GetInt(p, "width", 1280)));
            int height = Math.Min(2160, Math.Max(240, JsonHelper.GetInt(p, "height", 720)));
            string outputPath = JsonHelper.GetString(p, "outputPath", "");

            if (string.IsNullOrWhiteSpace(outputPath))
            {
                outputPath = Path.Combine(Path.GetTempPath(), string.Format("c3d_view_{0}.png", DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")));
            }
            else
            {
                outputPath = Path.GetFullPath(outputPath);
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }

            using (Bitmap bmp = DocumentExtension.CapturePreviewImage(doc, (uint)width, (uint)height))
            {
                if (bmp == null)
                {
                    throw new InvalidOperationException("AutoCAD CapturePreviewImage returned null.");
                }
                bmp.Save(outputPath, ImageFormat.Png);
            }

            FileInfo fi = new FileInfo(outputPath);
            return new Dictionary<string, object>
            {
                { "saved", true },
                { "outputPath", outputPath },
                { "width", width },
                { "height", height },
                { "fileSizeBytes", fi.Exists ? fi.Length : 0 }
            };
        }

        public static Dictionary<string, object> PrepareAndLaunchLisp(Dictionary<string, object> p)
        {
            Document doc = RequireActiveDocument();
            string expression = JsonHelper.GetString(p, "expression", "");
            string filePath = JsonHelper.GetString(p, "filePath", "");
            if (string.IsNullOrWhiteSpace(expression) && string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Provide either 'expression' (AutoLISP code) or 'filePath' (.lsp file path).");
            }

            string token = Guid.NewGuid().ToString("N");
            string tempDir = Path.GetTempPath();
            string wrapperFile = Path.Combine(tempDir, "c3d_mcp_lisp_" + token + ".lsp");
            string outFile = Path.Combine(tempDir, "c3d_mcp_lisp_" + token + ".out");
            string doneFile = Path.Combine(tempDir, "c3d_mcp_lisp_" + token + ".done");

            string lispOutPath = EscapeLispString(outFile.Replace('\\', '/'));
            string lispDonePath = EscapeLispString(doneFile.Replace('\\', '/'));

            StringBuilder body = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                string fullLsp = Path.GetFullPath(filePath);
                if (!File.Exists(fullLsp))
                {
                    throw new FileNotFoundException("LISP file not found: " + fullLsp, fullLsp);
                }
                body.AppendFormat("(load \"{0}\")\n", EscapeLispString(fullLsp.Replace('\\', '/')));
            }
            if (!string.IsNullOrWhiteSpace(expression))
            {
                body.AppendLine(expression);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("(vl-load-com)");
            sb.AppendLine("(defun _c3d_mcp_exec_once ( / res f fd)");
            sb.AppendLine("  (setq res (vl-catch-all-apply (function (lambda ()");
            sb.AppendLine(body.ToString());
            sb.AppendLine("  ))))");
            sb.AppendFormat("  (setq f (open \"{0}\" \"w\"))\n", lispOutPath);
            sb.AppendLine("  (if f (progn");
            sb.AppendLine("    (if (vl-catch-all-error-p res)");
            sb.AppendLine("      (progn (write-line \"ERROR\" f) (write-line (vl-catch-all-error-message res) f))");
            sb.AppendLine("      (progn (write-line \"OK\" f) (write-line (vl-prin1-to-string res) f))");
            sb.AppendLine("    )");
            sb.AppendLine("    (close f)");
            sb.AppendLine("  ))");
            sb.AppendFormat("  (setq fd (open \"{0}\" \"w\"))\n", lispDonePath);
            sb.AppendLine("  (if fd (progn (write-line \"done\" fd) (close fd)))");
            sb.AppendLine("  (princ)");
            sb.AppendLine(")");
            sb.AppendLine("(_c3d_mcp_exec_once)");

            File.WriteAllText(wrapperFile, sb.ToString(), new UTF8Encoding(false));

            string cmd = string.Format("(load \"{0}\") ", EscapeLispString(wrapperFile.Replace('\\', '/')));
            doc.SendStringToExecute(cmd, true, false, false);

            return new Dictionary<string, object>
            {
                { "wrapperFile", wrapperFile },
                { "outFile", outFile },
                { "doneFile", doneFile }
            };
        }

        private static string EscapeLispString(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
