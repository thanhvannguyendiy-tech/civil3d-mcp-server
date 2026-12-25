using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.Civil;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using Autodesk.Civil.DatabaseServices.Styles;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;

namespace Civil3DMcpBridge
{
    internal static class CivilHandlers
    {
        private static ObjectId ResolveStyleId(IEnumerable styleCollection, Transaction tr, string requestedName, string styleCategory)
        {
            ObjectId firstId = ObjectId.Null;
            List<string> available = new List<string>();
            if (styleCollection != null)
            {
                foreach (object item in styleCollection)
                {
                    if (!(item is ObjectId)) continue;
                    ObjectId id = (ObjectId)item;
                    if (id.IsNull || id.IsErased) continue;
                    if (firstId.IsNull) firstId = id;
                    StyleBase sb = tr.GetObject(id, OpenMode.ForRead) as StyleBase;
                    if (sb != null)
                    {
                        available.Add(sb.Name);
                        if (!string.IsNullOrWhiteSpace(requestedName) &&
                            string.Equals(sb.Name, requestedName, StringComparison.OrdinalIgnoreCase))
                        {
                            return id;
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(requestedName))
            {
                throw new ArgumentException(string.Format(
                    "{0} '{1}' not found. Available styles: {2}",
                    styleCategory, requestedName, available.Count > 0 ? string.Join(", ", available.ToArray()) : "(none)"));
            }
            return firstId;
        }

        private static List<string> CollectStyleNames(IEnumerable styleCollection, Transaction tr)
        {
            List<string> names = new List<string>();
            if (styleCollection == null) return names;
            foreach (object item in styleCollection)
            {
                if (!(item is ObjectId)) continue;
                ObjectId id = (ObjectId)item;
                if (id.IsNull || id.IsErased) continue;
                StyleBase sb = tr.GetObject(id, OpenMode.ForRead) as StyleBase;
                if (sb != null) names.Add(sb.Name);
            }
            return names;
        }

        private static ObjectId FindSurfaceIdByName(CivilDocument cdoc, Transaction tr, string surfaceName)
        {
            List<string> available = new List<string>();
            foreach (ObjectId id in cdoc.GetSurfaceIds())
            {
                CivilSurface s = tr.GetObject(id, OpenMode.ForRead) as CivilSurface;
                if (s == null) continue;
                available.Add(s.Name);
                if (string.Equals(s.Name, surfaceName, StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
            throw new ArgumentException(string.Format(
                "Surface '{0}' not found. Available surfaces: {1}",
                surfaceName, available.Count > 0 ? string.Join(", ", available.ToArray()) : "(none)"));
        }

        private static ObjectId FindAlignmentIdByName(CivilDocument cdoc, Transaction tr, string alignmentName)
        {
            List<string> available = new List<string>();
            foreach (ObjectId id in cdoc.GetAlignmentIds())
            {
                Alignment a = tr.GetObject(id, OpenMode.ForRead) as Alignment;
                if (a == null) continue;
                available.Add(a.Name);
                if (string.Equals(a.Name, alignmentName, StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
            throw new ArgumentException(string.Format(
                "Alignment '{0}' not found. Available alignments: {1}",
                alignmentName, available.Count > 0 ? string.Join(", ", available.ToArray()) : "(none)"));
        }

        private static ObjectId FindPointGroupIdByName(CivilDocument cdoc, Transaction tr, string groupName)
        {
            List<string> available = new List<string>();
            foreach (ObjectId id in cdoc.PointGroups)
            {
                PointGroup pg = tr.GetObject(id, OpenMode.ForRead) as PointGroup;
                if (pg == null) continue;
                available.Add(pg.Name);
                if (string.Equals(pg.Name, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
            throw new ArgumentException(string.Format(
                "Point Group '{0}' not found. Available groups: {1}",
                groupName, available.Count > 0 ? string.Join(", ", available.ToArray()) : "(none)"));
        }

        private static ObjectId FindSiteIdByName(CivilDocument cdoc, Transaction tr, string siteName)
        {
            if (string.IsNullOrWhiteSpace(siteName))
            {
                return ObjectId.Null;
            }
            foreach (ObjectId id in cdoc.GetSiteIds())
            {
                Site s = tr.GetObject(id, OpenMode.ForRead) as Site;
                if (s != null && string.Equals(s.Name, siteName, StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }
            throw new ArgumentException("Site not found: " + siteName);
        }

        private static bool WildcardMatch(string input, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return true;
            if (input == null) input = "";
            if (!pattern.Contains("*") && !pattern.Contains("?"))
            {
                return input.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase);
        }

        public static Dictionary<string, object> ListStyles()
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                StylesRoot styles = cdoc.Styles;
                Dictionary<string, object> res = new Dictionary<string, object>
                {
                    { "surfaceStyles", CollectStyleNames(styles.SurfaceStyles, tr) },
                    { "alignmentStyles", CollectStyleNames(styles.AlignmentStyles, tr) },
                    { "alignmentLabelSets", CollectStyleNames(styles.LabelSetStyles.AlignmentLabelSetStyles, tr) },
                    { "profileStyles", CollectStyleNames(styles.ProfileStyles, tr) },
                    { "profileLabelSets", CollectStyleNames(styles.LabelSetStyles.ProfileLabelSetStyles, tr) },
                    { "pointStyles", CollectStyleNames(styles.PointStyles, tr) },
                    { "featureLineStyles", CollectStyleNames(styles.FeatureLineStyles, tr) },
                    { "corridorStyles", CollectStyleNames(styles.CorridorStyles, tr) },
                    { "pipeStyles", CollectStyleNames(styles.PipeStyles, tr) },
                    { "structureStyles", CollectStyleNames(styles.StructureStyles, tr) }
                };
                tr.Commit();
                return res;
            }
        }

        public static Dictionary<string, object> ListCogoPoints(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string groupName = JsonHelper.GetString(p, "pointGroupName", null);
            string descPattern = JsonHelper.GetString(p, "rawDescriptionPattern", null);
            double? minElev = JsonHelper.GetNullableDouble(p, "minElevation");
            double? maxElev = JsonHelper.GetNullableDouble(p, "maxElevation");
            Dictionary<string, object> bounds = JsonHelper.GetDict(p, "bounds");
            int offset = Math.Max(0, JsonHelper.GetInt(p, "offset", 0));
            int limit = Math.Min(5000, Math.Max(1, JsonHelper.GetInt(p, "limit", 200)));

            double bMinX = 0, bMinY = 0, bMaxX = 0, bMaxY = 0;
            bool hasBounds = bounds != null;
            if (hasBounds)
            {
                bMinX = JsonHelper.GetDouble(bounds, "minX", double.MinValue);
                bMinY = JsonHelper.GetDouble(bounds, "minY", double.MinValue);
                bMaxX = JsonHelper.GetDouble(bounds, "maxX", double.MaxValue);
                bMaxY = JsonHelper.GetDouble(bounds, "maxY", double.MaxValue);
            }

            List<object> points = new List<object>();
            int totalMatched = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<ObjectId> candidateIds = new List<ObjectId>();
                if (!string.IsNullOrWhiteSpace(groupName))
                {
                    ObjectId pgId = FindPointGroupIdByName(cdoc, tr, groupName);
                    PointGroup pg = (PointGroup)tr.GetObject(pgId, OpenMode.ForRead);
                    uint[] nums = pg.GetPointNumbers();
                    if (nums != null)
                    {
                        foreach (uint num in nums)
                        {
                            try
                            {
                                ObjectId ptId = cdoc.CogoPoints.GetPointByPointNumber(num);
                                if (!ptId.IsNull && !ptId.IsErased) candidateIds.Add(ptId);
                            }
                            catch { }
                        }
                    }
                }
                else
                {
                    foreach (ObjectId ptId in cdoc.GetAllPointIds())
                    {
                        if (!ptId.IsNull && !ptId.IsErased) candidateIds.Add(ptId);
                    }
                }

                foreach (ObjectId ptId in candidateIds)
                {
                    CogoPoint cp = tr.GetObject(ptId, OpenMode.ForRead) as CogoPoint;
                    if (cp == null) continue;

                    if (!string.IsNullOrEmpty(descPattern) && !WildcardMatch(cp.RawDescription, descPattern))
                    {
                        continue;
                    }
                    if (minElev.HasValue && cp.Elevation < minElev.Value) continue;
                    if (maxElev.HasValue && cp.Elevation > maxElev.Value) continue;
                    if (hasBounds)
                    {
                        if (cp.Easting < bMinX || cp.Easting > bMaxX || cp.Northing < bMinY || cp.Northing > bMaxY)
                        {
                            continue;
                        }
                    }

                    totalMatched++;
                    if (totalMatched <= offset) continue;
                    if (points.Count < limit)
                    {
                        points.Add(new Dictionary<string, object>
                        {
                            { "handle", cp.Handle.ToString() },
                            { "pointNumber", cp.PointNumber },
                            { "pointName", cp.PointName ?? "" },
                            { "rawDescription", cp.RawDescription ?? "" },
                            { "fullDescription", cp.FullDescription ?? "" },
                            { "x", JsonHelper.SafeDouble(cp.Easting) },
                            { "y", JsonHelper.SafeDouble(cp.Northing) },
                            { "z", JsonHelper.SafeDouble(cp.Elevation) }
                        });
                    }
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "totalMatched", totalMatched },
                { "offset", offset },
                { "returnedCount", points.Count },
                { "points", points }
            };
        }

        public static Dictionary<string, object> CreateCogoPoints(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            List<Dictionary<string, object>> toCreate = new List<Dictionary<string, object>>();
            List<object> inlinePts = JsonHelper.GetList(p, "points");
            string csvPath = JsonHelper.GetString(p, "csvPath", null);

            if (inlinePts != null && inlinePts.Count > 0)
            {
                foreach (object item in inlinePts)
                {
                    Dictionary<string, object> d = item as Dictionary<string, object>;
                    if (d != null)
                    {
                        toCreate.Add(d);
                    }
                    else
                    {
                        Point3d pt = JsonHelper.ParsePoint3d(item, 0.0);
                        toCreate.Add(new Dictionary<string, object>
                        {
                            { "x", pt.X },
                            { "y", pt.Y },
                            { "z", pt.Z }
                        });
                    }
                }
            }
            else if (!string.IsNullOrWhiteSpace(csvPath))
            {
                string fullCsv = Path.GetFullPath(csvPath);
                if (!File.Exists(fullCsv))
                {
                    throw new FileNotFoundException("CSV/TXT file not found: " + fullCsv, fullCsv);
                }
                string format = JsonHelper.GetString(p, "format", "PENZD").Trim().ToUpperInvariant();
                string delimStr = JsonHelper.GetString(p, "delimiter", ",");
                bool skipHeader = JsonHelper.GetBool(p, "skipHeader", false);
                char delim = delimStr.Length > 0 ? delimStr[0] : ',';
                if (delimStr == "\\t" || delimStr.Equals("tab", StringComparison.OrdinalIgnoreCase)) delim = '\t';
                else if (delimStr.Equals("space", StringComparison.OrdinalIgnoreCase)) delim = ' ';

                string[] lines = File.ReadAllLines(fullCsv);
                for (int li = 0; li < lines.Length; li++)
                {
                    if (li == 0 && skipHeader) continue;
                    string line = lines[li].Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;

                    string[] parts = delim == ' '
                        ? line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                        : line.Split(delim);

                    double x = 0, y = 0, z = 0;
                    string rawDesc = "";
                    int? ptNum = null;

                    if (format == "PENZD" && parts.Length >= 4)
                    {
                        int n;
                        if (int.TryParse(parts[0].Trim(), out n) && n > 0) ptNum = n;
                        x = double.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
                        y = double.Parse(parts[2].Trim(), CultureInfo.InvariantCulture);
                        z = double.Parse(parts[3].Trim(), CultureInfo.InvariantCulture);
                        if (parts.Length >= 5) rawDesc = parts[4].Trim();
                    }
                    else if (format == "PNEZD" && parts.Length >= 4)
                    {
                        int n;
                        if (int.TryParse(parts[0].Trim(), out n) && n > 0) ptNum = n;
                        y = double.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
                        x = double.Parse(parts[2].Trim(), CultureInfo.InvariantCulture);
                        z = double.Parse(parts[3].Trim(), CultureInfo.InvariantCulture);
                        if (parts.Length >= 5) rawDesc = parts[4].Trim();
                    }
                    else if ((format == "ENZD" || format == "XYZD" || format == "ENZ" || format == "XYZ") && parts.Length >= 3)
                    {
                        x = double.Parse(parts[0].Trim(), CultureInfo.InvariantCulture);
                        y = double.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
                        z = double.Parse(parts[2].Trim(), CultureInfo.InvariantCulture);
                        if (parts.Length >= 4) rawDesc = parts[3].Trim();
                    }
                    else if ((format == "NEZD" || format == "NEZ") && parts.Length >= 3)
                    {
                        y = double.Parse(parts[0].Trim(), CultureInfo.InvariantCulture);
                        x = double.Parse(parts[1].Trim(), CultureInfo.InvariantCulture);
                        z = double.Parse(parts[2].Trim(), CultureInfo.InvariantCulture);
                        if (parts.Length >= 4) rawDesc = parts[3].Trim();
                    }
                    else
                    {
                        throw new ArgumentException(string.Format("Line {0} does not match format '{1}': {2}", li + 1, format, line));
                    }

                    Dictionary<string, object> row = new Dictionary<string, object>
                    {
                        { "x", x },
                        { "y", y },
                        { "z", z },
                        { "rawDescription", rawDesc }
                    };
                    if (ptNum.HasValue) row["pointNumber"] = ptNum.Value;
                    toCreate.Add(row);
                }
            }
            else
            {
                throw new ArgumentException("Provide either 'points' array or 'csvPath'.");
            }

            if (toCreate.Count == 0)
            {
                throw new ArgumentException("No valid points found to create.");
            }

            bool updatePointGroups = JsonHelper.GetBool(p, "updatePointGroups", true);
            List<object> createdSample = new List<object>();
            List<string> warnings = new List<string>();
            int createdCount = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                for (int i = 0; i < toCreate.Count; i++)
                {
                    Dictionary<string, object> spec = toCreate[i];
                    Point3d pt = JsonHelper.ParsePoint3d(spec, 0.0);
                    string rawDesc = JsonHelper.GetString(spec, "rawDescription", "");
                    string ptName = JsonHelper.GetString(spec, "pointName", null);
                    int requestedNum = JsonHelper.GetInt(spec, "pointNumber", 0);

                    ObjectId id = cdoc.CogoPoints.Add(pt, rawDesc, true);
                    CogoPoint cp = tr.GetObject(id, OpenMode.ForWrite) as CogoPoint;
                    if (cp != null)
                    {
                        if (!string.IsNullOrWhiteSpace(ptName))
                        {
                            try { cp.PointName = ptName; }
                            catch (Exception ex) { warnings.Add(string.Format("Point[{0}] name '{1}': {2}", i, ptName, ex.Message)); }
                        }
                        if (requestedNum > 0)
                        {
                            try { cp.PointNumber = (uint)requestedNum; }
                            catch (Exception ex) { warnings.Add(string.Format("Point[{0}] number {1}: {2}", i, requestedNum, ex.Message)); }
                        }
                        createdCount++;
                        if (createdSample.Count < 100)
                        {
                            createdSample.Add(new Dictionary<string, object>
                            {
                                { "handle", cp.Handle.ToString() },
                                { "pointNumber", cp.PointNumber },
                                { "pointName", cp.PointName ?? "" },
                                { "rawDescription", cp.RawDescription ?? "" },
                                { "x", JsonHelper.SafeDouble(cp.Easting) },
                                { "y", JsonHelper.SafeDouble(cp.Northing) },
                                { "z", JsonHelper.SafeDouble(cp.Elevation) }
                            });
                        }
                    }
                }

                if (updatePointGroups)
                {
                    try { cdoc.PointGroups.UpdateAllPointGroups(); } catch { }
                }

                tr.Commit();
                doc.Editor.UpdateScreen();
            }

            return new Dictionary<string, object>
            {
                { "createdCount", createdCount },
                { "samplePoints", createdSample },
                { "sampleTruncated", createdCount > createdSample.Count },
                { "warnings", warnings }
            };
        }

        public static Dictionary<string, object> ListPointGroups()
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            List<object> groups = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId pgId in cdoc.PointGroups)
                {
                    PointGroup pg = tr.GetObject(pgId, OpenMode.ForRead) as PointGroup;
                    if (pg == null) continue;

                    Dictionary<string, object> queryInfo = null;
                    try
                    {
                        StandardPointGroupQuery sq = pg.GetQuery() as StandardPointGroupQuery;
                        if (sq != null)
                        {
                            queryInfo = new Dictionary<string, object>
                            {
                                { "includeAllPoints", sq.IncludeAllPoints },
                                { "includeRawDescriptions", sq.IncludeRawDescriptions ?? "" },
                                { "excludeRawDescriptions", sq.ExcludeRawDescriptions ?? "" },
                                { "includeNumbers", sq.IncludeNumbers ?? "" },
                                { "excludeNumbers", sq.ExcludeNumbers ?? "" },
                                { "includeNames", sq.IncludeNames ?? "" },
                                { "includeElevations", sq.IncludeElevations ?? "" }
                            };
                        }
                    }
                    catch { }

                    groups.Add(new Dictionary<string, object>
                    {
                        { "handle", pg.Handle.ToString() },
                        { "name", pg.Name },
                        { "description", pg.Description ?? "" },
                        { "pointsCount", pg.PointsCount },
                        { "isOutOfDate", pg.IsOutOfDate },
                        { "isLocked", pg.IsLocked },
                        { "query", queryInfo }
                    });
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", groups.Count },
                { "pointGroups", groups }
            };
        }

        public static Dictionary<string, object> CreatePointGroup(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            string name = JsonHelper.RequireString(p, "name");
            string description = JsonHelper.GetString(p, "description", "");

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId pgId = cdoc.PointGroups.Add(name);
                PointGroup pg = (PointGroup)tr.GetObject(pgId, OpenMode.ForWrite);
                if (!string.IsNullOrEmpty(description)) pg.Description = description;

                StandardPointGroupQuery query = new StandardPointGroupQuery();
                bool includeAll = JsonHelper.GetBool(p, "includeAllPoints", false);
                string incRaw = JsonHelper.GetString(p, "includeRawDescriptions", "");
                string excRaw = JsonHelper.GetString(p, "excludeRawDescriptions", "");
                string incNums = JsonHelper.GetString(p, "includeNumbers", "");
                string excNums = JsonHelper.GetString(p, "excludeNumbers", "");
                string incNames = JsonHelper.GetString(p, "includeNames", "");
                string incElev = JsonHelper.GetString(p, "includeElevations", "");

                if (includeAll)
                {
                    query.IncludeAllPoints = true;
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(incRaw)) query.IncludeRawDescriptions = incRaw;
                    if (!string.IsNullOrWhiteSpace(excRaw)) query.ExcludeRawDescriptions = excRaw;
                    if (!string.IsNullOrWhiteSpace(incNums)) query.IncludeNumbers = incNums;
                    if (!string.IsNullOrWhiteSpace(excNums)) query.ExcludeNumbers = excNums;
                    if (!string.IsNullOrWhiteSpace(incNames)) query.IncludeNames = incNames;
                    if (!string.IsNullOrWhiteSpace(incElev)) query.IncludeElevations = incElev;
                }

                pg.SetQuery(query);
                pg.Update();

                Dictionary<string, object> result = new Dictionary<string, object>
                {
                    { "created", true },
                    { "handle", pg.Handle.ToString() },
                    { "name", pg.Name },
                    { "pointsCount", pg.PointsCount }
                };

                tr.Commit();
                doc.Editor.UpdateScreen();
                return result;
            }
        }

        private static Dictionary<string, object> DescribeSurface(CivilSurface surf, Transaction tr)
        {
            Dictionary<string, object> item = new Dictionary<string, object>
            {
                { "handle", surf.Handle.ToString() },
                { "name", surf.Name },
                { "surfaceType", surf.GetType().Name },
                { "description", surf.Description ?? "" },
                { "styleName", surf.StyleName ?? "" },
                { "isOutOfDate", surf.IsOutOfDate }
            };

            try
            {
                GeneralSurfaceProperties gp = surf.GetGeneralProperties();
                item["pointCount"] = gp.NumberOfPoints;
                item["minElevation"] = JsonHelper.SafeDouble(gp.MinimumElevation);
                item["maxElevation"] = JsonHelper.SafeDouble(gp.MaximumElevation);
                item["meanElevation"] = JsonHelper.SafeDouble(gp.MeanElevation);
                item["bounds"] = new Dictionary<string, object>
                {
                    { "minX", JsonHelper.SafeDouble(gp.MinimumCoordinateX) },
                    { "minY", JsonHelper.SafeDouble(gp.MinimumCoordinateY) },
                    { "maxX", JsonHelper.SafeDouble(gp.MaximumCoordinateX) },
                    { "maxY", JsonHelper.SafeDouble(gp.MaximumCoordinateY) }
                };
            }
            catch { }

            TinSurface tin = surf as TinSurface;
            if (tin != null)
            {
                try
                {
                    TinSurfaceProperties tp = tin.GetTinProperties();
                    item["triangleCount"] = tp.NumberOfTriangles;
                    item["minTriangleArea"] = JsonHelper.SafeDouble(tp.MinimumTriangleArea);
                    item["maxTriangleArea"] = JsonHelper.SafeDouble(tp.MaximumTriangleArea);
                }
                catch { }
            }

            TinVolumeSurface vol = surf as TinVolumeSurface;
            if (vol != null)
            {
                try
                {
                    VolumeSurfaceProperties vp = vol.GetVolumeProperties();
                    CivilSurface baseS = !vp.BaseSurface.IsNull ? tr.GetObject(vp.BaseSurface, OpenMode.ForRead) as CivilSurface : null;
                    CivilSurface compS = !vp.ComparisonSurface.IsNull ? tr.GetObject(vp.ComparisonSurface, OpenMode.ForRead) as CivilSurface : null;
                    item["volume"] = new Dictionary<string, object>
                    {
                        { "baseSurface", baseS != null ? baseS.Name : "" },
                        { "comparisonSurface", compS != null ? compS.Name : "" },
                        { "cutFactor", JsonHelper.SafeDouble(vp.CutFactor) },
                        { "fillFactor", JsonHelper.SafeDouble(vp.FillFactor) },
                        { "unadjustedCutVolume", JsonHelper.SafeDouble(vp.UnadjustedCutVolume) },
                        { "unadjustedFillVolume", JsonHelper.SafeDouble(vp.UnadjustedFillVolume) },
                        { "unadjustedNetVolume", JsonHelper.SafeDouble(vp.UnadjustedNetVolume) },
                        { "adjustedCutVolume", JsonHelper.SafeDouble(vp.AdjustedCutVolume) },
                        { "adjustedFillVolume", JsonHelper.SafeDouble(vp.AdjustedFillVolume) },
                        { "adjustedNetVolume", JsonHelper.SafeDouble(vp.AdjustedNetVolume) }
                    };
                }
                catch { }
            }

            return item;
        }

        public static Dictionary<string, object> ListSurfaces()
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            List<object> surfaces = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in cdoc.GetSurfaceIds())
                {
                    CivilSurface surf = tr.GetObject(id, OpenMode.ForRead) as CivilSurface;
                    if (surf != null)
                    {
                        surfaces.Add(DescribeSurface(surf, tr));
                    }
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", surfaces.Count },
                { "surfaces", surfaces }
            };
        }

        public static Dictionary<string, object> CreateTinSurface(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string name = JsonHelper.RequireString(p, "name");
            string description = JsonHelper.GetString(p, "description", "");
            string styleName = JsonHelper.GetString(p, "styleName", null);
            string layerName = JsonHelper.GetString(p, "layerName", null);
            List<string> pointGroupNames = JsonHelper.GetStringList(p, "pointGroupNames");
            List<object> rawPoints = JsonHelper.GetList(p, "points");
            List<string> breaklineHandles = JsonHelper.GetStringList(p, "breaklineHandles");
            List<string> contourHandles = JsonHelper.GetStringList(p, "contourHandles");

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId styleId = ResolveStyleId(cdoc.Styles.SurfaceStyles, tr, styleName, "SurfaceStyle");
                ObjectId surfId = styleId.IsNull
                    ? TinSurface.Create(db, name)
                    : TinSurface.Create(name, styleId);

                TinSurface tin = (TinSurface)tr.GetObject(surfId, OpenMode.ForWrite);
                if (!string.IsNullOrEmpty(description)) tin.Description = description;
                if (!string.IsNullOrWhiteSpace(layerName))
                {
                    DrawingHandlers.EnsureLayer(db, tr, layerName, 7);
                    tin.Layer = layerName;
                }

                int groupsAdded = 0;
                if (pointGroupNames != null)
                {
                    foreach (string pgName in pointGroupNames)
                    {
                        ObjectId pgId = FindPointGroupIdByName(cdoc, tr, pgName);
                        tin.PointGroupsDefinition.AddPointGroup(pgId);
                        groupsAdded++;
                    }
                }

                int directPointsAdded = 0;
                if (rawPoints != null && rawPoints.Count > 0)
                {
                    Point3dCollection pts = new Point3dCollection();
                    foreach (object ptObj in rawPoints)
                    {
                        pts.Add(JsonHelper.ParsePoint3d(ptObj, 0.0));
                    }
                    tin.AddVertices(pts);
                    directPointsAdded = pts.Count;
                }

                int breaklinesAdded = 0;
                if (breaklineHandles != null && breaklineHandles.Count > 0)
                {
                    ObjectIdCollection blIds = new ObjectIdCollection();
                    foreach (string h in breaklineHandles)
                    {
                        ObjectId oid;
                        if (JsonHelper.TryParseHandle(db, h, out oid)) blIds.Add(oid);
                    }
                    if (blIds.Count > 0)
                    {
                        double midOrd = JsonHelper.GetDouble(p, "midOrdinateDistance", 0.1);
                        double maxDist = JsonHelper.GetDouble(p, "maximumDistance", 0.0);
                        double weedDist = JsonHelper.GetDouble(p, "weedingDistance", 0.0);
                        double weedAng = JsonHelper.GetDouble(p, "weedingAngle", 0.0);
                        tin.BreaklinesDefinition.AddStandardBreaklines(blIds, midOrd, maxDist, weedDist, weedAng);
                        breaklinesAdded = blIds.Count;
                    }
                }

                int contoursAdded = 0;
                if (contourHandles != null && contourHandles.Count > 0)
                {
                    ObjectIdCollection cIds = new ObjectIdCollection();
                    foreach (string h in contourHandles)
                    {
                        ObjectId oid;
                        if (JsonHelper.TryParseHandle(db, h, out oid)) cIds.Add(oid);
                    }
                    if (cIds.Count > 0)
                    {
                        double midOrd = JsonHelper.GetDouble(p, "midOrdinateDistance", 0.1);
                        double maxDist = JsonHelper.GetDouble(p, "maximumDistance", 0.0);
                        double weedDist = JsonHelper.GetDouble(p, "weedingDistance", 0.0);
                        double weedAng = JsonHelper.GetDouble(p, "weedingAngle", 0.0);
                        tin.ContoursDefinition.AddContours(cIds, midOrd, maxDist, weedDist, weedAng);
                        contoursAdded = cIds.Count;
                    }
                }

                tin.Rebuild();
                Dictionary<string, object> info = DescribeSurface(tin, tr);
                info["created"] = true;
                info["pointGroupsAdded"] = groupsAdded;
                info["directPointsAdded"] = directPointsAdded;
                info["breaklinesAdded"] = breaklinesAdded;
                info["contoursAdded"] = contoursAdded;

                tr.Commit();
                doc.Editor.UpdateScreen();
                return info;
            }
        }

        public static Dictionary<string, object> SampleSurfaceElevation(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string surfaceName = JsonHelper.RequireString(p, "surfaceName");
            List<object> pts = JsonHelper.GetList(p, "points");
            if (pts == null || pts.Count == 0)
            {
                throw new ArgumentException("Parameter 'points' must be a non-empty array of {x, y, label?} or [x, y].");
            }
            bool includeSlope = JsonHelper.GetBool(p, "includeSlope", true);

            List<object> samples = new List<object>();
            int onSurfaceCount = 0;

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId surfId = FindSurfaceIdByName(cdoc, tr, surfaceName);
                CivilSurface surf = (CivilSurface)tr.GetObject(surfId, OpenMode.ForRead);

                for (int i = 0; i < pts.Count; i++)
                {
                    Point2d pt2 = JsonHelper.ParsePoint2d(pts[i]);
                    string label = null;
                    Dictionary<string, object> pd = pts[i] as Dictionary<string, object>;
                    if (pd != null) label = JsonHelper.GetString(pd, "label", null);

                    Dictionary<string, object> row = new Dictionary<string, object>
                    {
                        { "index", i },
                        { "x", JsonHelper.SafeDouble(pt2.X) },
                        { "y", JsonHelper.SafeDouble(pt2.Y) }
                    };
                    if (label != null) row["label"] = label;

                    try
                    {
                        double elev = surf.FindElevationAtXY(pt2.X, pt2.Y);
                        row["onSurface"] = true;
                        row["elevation"] = JsonHelper.SafeDouble(elev);
                        onSurfaceCount++;

                        if (includeSlope)
                        {
                            try
                            {
                                double slope = surf.FindSlopeAtXY(pt2.X, pt2.Y);
                                double dirRad = surf.FindDirectionAtXY(pt2.X, pt2.Y);
                                row["slopeRatio"] = JsonHelper.SafeDouble(slope);
                                row["slopePercent"] = JsonHelper.SafeDouble(slope * 100.0);
                                row["slopeDirectionDeg"] = JsonHelper.SafeDouble(dirRad * 180.0 / Math.PI);
                            }
                            catch { }
                        }
                    }
                    catch (PointNotOnEntityException)
                    {
                        row["onSurface"] = false;
                        row["elevation"] = null;
                    }
                    catch (Exception ex)
                    {
                        row["onSurface"] = false;
                        row["elevation"] = null;
                        row["note"] = ex.Message;
                    }

                    samples.Add(row);
                }

                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "surfaceName", surfaceName },
                { "totalQueried", samples.Count },
                { "onSurfaceCount", onSurfaceCount },
                { "samples", samples }
            };
        }

        public static Dictionary<string, object> CreateVolumeSurface(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string name = JsonHelper.RequireString(p, "name");
            string baseName = JsonHelper.RequireString(p, "baseSurfaceName");
            string compName = JsonHelper.RequireString(p, "comparisonSurfaceName");
            string styleName = JsonHelper.GetString(p, "styleName", null);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId baseId = FindSurfaceIdByName(cdoc, tr, baseName);
                ObjectId compId = FindSurfaceIdByName(cdoc, tr, compName);
                ObjectId styleId = ResolveStyleId(cdoc.Styles.SurfaceStyles, tr, styleName, "SurfaceStyle");

                ObjectId volId = styleId.IsNull
                    ? TinVolumeSurface.Create(name, baseId, compId)
                    : TinVolumeSurface.Create(name, baseId, compId, styleId);

                TinVolumeSurface volSurf = (TinVolumeSurface)tr.GetObject(volId, OpenMode.ForWrite);
                volSurf.Rebuild();

                Dictionary<string, object> info = DescribeSurface(volSurf, tr);
                info["created"] = true;

                tr.Commit();
                doc.Editor.UpdateScreen();
                return info;
            }
        }

        public static Dictionary<string, object> ListAlignments()
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            List<object> alignments = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in cdoc.GetAlignmentIds())
                {
                    Alignment a = tr.GetObject(id, OpenMode.ForRead) as Alignment;
                    if (a == null) continue;

                    List<string> profileNames = new List<string>();
                    foreach (ObjectId pid in a.GetProfileIds())
                    {
                        Profile prof = tr.GetObject(pid, OpenMode.ForRead) as Profile;
                        if (prof != null) profileNames.Add(prof.Name);
                    }

                    List<string> slgNames = new List<string>();
                    foreach (ObjectId slgId in a.GetSampleLineGroupIds())
                    {
                        SampleLineGroup slg = tr.GetObject(slgId, OpenMode.ForRead) as SampleLineGroup;
                        if (slg != null) slgNames.Add(slg.Name);
                    }

                    alignments.Add(new Dictionary<string, object>
                    {
                        { "handle", a.Handle.ToString() },
                        { "name", a.Name },
                        { "description", a.Description ?? "" },
                        { "siteName", a.IsSiteless ? "" : (a.SiteName ?? "") },
                        { "isSiteless", a.IsSiteless },
                        { "styleName", a.StyleName ?? "" },
                        { "startingStation", JsonHelper.SafeDouble(a.StartingStation) },
                        { "endingStation", JsonHelper.SafeDouble(a.EndingStation) },
                        { "length", JsonHelper.SafeDouble(a.Length) },
                        { "entityCount", a.Entities != null ? a.Entities.Count : 0 },
                        { "profiles", profileNames },
                        { "sampleLineGroups", slgNames }
                    });
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", alignments.Count },
                { "alignments", alignments }
            };
        }

        public static Dictionary<string, object> GetAlignmentGeometry(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string alignmentName = JsonHelper.RequireString(p, "alignmentName");
            double sampleInterval = JsonHelper.GetDouble(p, "sampleInterval", 0.0);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId alignId = FindAlignmentIdByName(cdoc, tr, alignmentName);
                Alignment align = (Alignment)tr.GetObject(alignId, OpenMode.ForRead);

                List<object> entities = new List<object>();
                HashSet<int> visited = new HashSet<int>();

                if (align.Entities != null && align.Entities.Count > 0)
                {
                    int curId = align.Entities.FirstEntity;
                    int safety = 0;
                    while (curId > 0 && !visited.Contains(curId) && safety < align.Entities.Count + 5)
                    {
                        safety++;
                        visited.Add(curId);
                        AlignmentEntity ent = align.Entities.EntityAtId(curId);
                        if (ent == null) break;

                        entities.Add(DescribeAlignmentEntity(ent));
                        if (curId == align.Entities.LastEntity) break;
                        try
                        {
                            curId = ent.EntityAfter;
                        }
                        catch
                        {
                            break;
                        }
                    }
                }

                List<object> samples = null;
                if (sampleInterval > 0.0)
                {
                    samples = new List<object>();
                    double sta = align.StartingStation;
                    double endSta = align.EndingStation;
                    int maxSamples = 2000;
                    while (sta <= endSta + 1e-6 && samples.Count < maxSamples)
                    {
                        double clamped = Math.Min(sta, endSta);
                        double e = 0, n = 0, bearing = 0;
                        align.PointLocation(clamped, 0.0, 0.001, ref e, ref n, ref bearing);
                        samples.Add(new Dictionary<string, object>
                        {
                            { "station", JsonHelper.SafeDouble(clamped) },
                            { "x", JsonHelper.SafeDouble(e) },
                            { "y", JsonHelper.SafeDouble(n) },
                            { "bearingDeg", JsonHelper.SafeDouble(bearing * 180.0 / Math.PI) }
                        });
                        if (clamped >= endSta) break;
                        sta += sampleInterval;
                    }
                }

                Dictionary<string, object> result = new Dictionary<string, object>
                {
                    { "name", align.Name },
                    { "handle", align.Handle.ToString() },
                    { "startingStation", JsonHelper.SafeDouble(align.StartingStation) },
                    { "endingStation", JsonHelper.SafeDouble(align.EndingStation) },
                    { "length", JsonHelper.SafeDouble(align.Length) },
                    { "entityCount", entities.Count },
                    { "entities", entities }
                };
                if (samples != null)
                {
                    result["samples"] = samples;
                }

                tr.Commit();
                return result;
            }
        }

        private static Dictionary<string, object> DescribeAlignmentEntity(AlignmentEntity ent)
        {
            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "entityId", ent.EntityId },
                { "entityType", ent.EntityType.ToString() },
                { "subEntityCount", ent.SubEntityCount }
            };

            AlignmentLine line = ent as AlignmentLine;
            if (line != null)
            {
                d["length"] = JsonHelper.SafeDouble(line.Length);
                d["directionDeg"] = JsonHelper.SafeDouble(line.Direction * 180.0 / Math.PI);
                d["startPoint"] = JsonHelper.Point2dToDict(line.StartPoint);
                d["endPoint"] = JsonHelper.Point2dToDict(line.EndPoint);
                d["startStation"] = JsonHelper.SafeDouble(line.StartStation);
                d["endStation"] = JsonHelper.SafeDouble(line.EndStation);
                return d;
            }

            AlignmentArc arc = ent as AlignmentArc;
            if (arc != null)
            {
                d["radius"] = JsonHelper.SafeDouble(arc.Radius);
                d["length"] = JsonHelper.SafeDouble(arc.Length);
                d["deltaDeg"] = JsonHelper.SafeDouble(arc.Delta * 180.0 / Math.PI);
                d["clockwise"] = arc.Clockwise;
                d["externalTangent"] = JsonHelper.SafeDouble(arc.ExternalTangent);
                d["externalSecant"] = JsonHelper.SafeDouble(arc.ExternalSecant);
                d["chordLength"] = JsonHelper.SafeDouble(arc.ChordLength);
                d["centerPoint"] = JsonHelper.Point2dToDict(arc.CenterPoint);
                d["startPoint"] = JsonHelper.Point2dToDict(arc.StartPoint);
                d["endPoint"] = JsonHelper.Point2dToDict(arc.EndPoint);
                d["startStation"] = JsonHelper.SafeDouble(arc.StartStation);
                d["endStation"] = JsonHelper.SafeDouble(arc.EndStation);
                try { d["piStation"] = JsonHelper.SafeDouble(arc.PIStation); } catch { }
                return d;
            }

            AlignmentSpiral spiral = ent as AlignmentSpiral;
            if (spiral != null)
            {
                d["length"] = JsonHelper.SafeDouble(spiral.Length);
                d["aParameter"] = JsonHelper.SafeDouble(spiral.A);
                d["radiusIn"] = JsonHelper.SafeDouble(spiral.RadiusIn);
                d["radiusOut"] = JsonHelper.SafeDouble(spiral.RadiusOut);
                d["spiralDefinition"] = spiral.SpiralDefinition.ToString();
                d["direction"] = spiral.Direction.ToString();
                d["startPoint"] = JsonHelper.Point2dToDict(spiral.StartPoint);
                d["endPoint"] = JsonHelper.Point2dToDict(spiral.EndPoint);
                d["startStation"] = JsonHelper.SafeDouble(spiral.StartStation);
                d["endStation"] = JsonHelper.SafeDouble(spiral.EndStation);
                return d;
            }

            List<object> subs = new List<object>();
            for (int i = 0; i < ent.SubEntityCount; i++)
            {
                AlignmentSubEntity sub = ent[i];
                if (sub == null) continue;
                Dictionary<string, object> sd = new Dictionary<string, object>
                {
                    { "subEntityType", sub.SubEntityType.ToString() },
                    { "startStation", JsonHelper.SafeDouble(sub.StartStation) },
                    { "endStation", JsonHelper.SafeDouble(sub.EndStation) },
                    { "length", JsonHelper.SafeDouble(sub.Length) },
                    { "startPoint", JsonHelper.Point2dToDict(sub.StartPoint) },
                    { "endPoint", JsonHelper.Point2dToDict(sub.EndPoint) }
                };
                AlignmentSubEntityArc subArc = sub as AlignmentSubEntityArc;
                if (subArc != null)
                {
                    sd["radius"] = JsonHelper.SafeDouble(subArc.Radius);
                    sd["deltaDeg"] = JsonHelper.SafeDouble(subArc.Delta * 180.0 / Math.PI);
                    sd["clockwise"] = subArc.Clockwise;
                }
                AlignmentSubEntitySpiral subSp = sub as AlignmentSubEntitySpiral;
                if (subSp != null)
                {
                    sd["aParameter"] = JsonHelper.SafeDouble(subSp.A);
                    sd["radiusIn"] = JsonHelper.SafeDouble(subSp.RadiusIn);
                    sd["radiusOut"] = JsonHelper.SafeDouble(subSp.RadiusOut);
                }
                subs.Add(sd);
            }
            d["subEntities"] = subs;
            return d;
        }

        public static Dictionary<string, object> CreateAlignment(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string name = JsonHelper.RequireString(p, "name");
            string siteName = JsonHelper.GetString(p, "siteName", null);
            string layerName = JsonHelper.GetString(p, "layerName", "C-ROAD");
            string styleName = JsonHelper.GetString(p, "styleName", null);
            string labelSetName = JsonHelper.GetString(p, "labelSetName", null);
            double? startingStation = JsonHelper.GetNullableDouble(p, "startingStation");

            string polylineHandle = JsonHelper.GetString(p, "polylineHandle", null);
            List<object> points = JsonHelper.GetList(p, "points");

            if (string.IsNullOrWhiteSpace(polylineHandle) && (points == null || points.Count < 2))
            {
                throw new ArgumentException("Provide either 'polylineHandle' OR 'points' (at least 2 PI vertices).");
            }

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId siteId = FindSiteIdByName(cdoc, tr, siteName);
                ObjectId layerId = DrawingHandlers.EnsureLayer(db, tr, layerName, 1);
                ObjectId styleId = ResolveStyleId(cdoc.Styles.AlignmentStyles, tr, styleName, "AlignmentStyle");
                ObjectId labelSetId = ResolveStyleId(cdoc.Styles.LabelSetStyles.AlignmentLabelSetStyles, tr, labelSetName, "AlignmentLabelSetStyle");

                ObjectId alignId;
                List<string> curveWarnings = new List<string>();

                if (!string.IsNullOrWhiteSpace(polylineHandle))
                {
                    ObjectId plId;
                    if (!JsonHelper.TryParseHandle(db, polylineHandle, out plId))
                    {
                        throw new ArgumentException("Polyline handle not found: " + polylineHandle);
                    }
                    PolylineOptions opts = new PolylineOptions();
                    opts.PlineId = plId;
                    opts.EraseExistingEntities = JsonHelper.GetBool(p, "eraseExisting", false);
                    opts.AddCurvesBetweenTangents = JsonHelper.GetBool(p, "addCurvesBetweenTangents", false);

                    alignId = Alignment.Create(cdoc, opts, name, siteId, layerId, styleId, labelSetId);
                }
                else
                {
                    alignId = Alignment.Create(cdoc, name, siteId, layerId, styleId, labelSetId);
                    Alignment newAlign = (Alignment)tr.GetObject(alignId, OpenMode.ForWrite);

                    List<Point3d> pis = new List<Point3d>();
                    List<double> radii = new List<double>();
                    foreach (object item in points)
                    {
                        Point3d pt = JsonHelper.ParsePoint3d(item, 0.0);
                        pis.Add(new Point3d(pt.X, pt.Y, 0.0));
                        double r = 0.0;
                        Dictionary<string, object> pd = item as Dictionary<string, object>;
                        if (pd != null) r = JsonHelper.GetDouble(pd, "radius", 0.0);
                        radii.Add(r);
                    }

                    List<int> lineEntityIds = new List<int>();
                    for (int i = 0; i < pis.Count - 1; i++)
                    {
                        AlignmentLine seg = newAlign.Entities.AddFixedLine(pis[i], pis[i + 1]);
                        lineEntityIds.Add(seg.EntityId);
                    }

                    for (int i = 1; i < pis.Count - 1; i++)
                    {
                        if (radii[i] > 0.0)
                        {
                            try
                            {
                                newAlign.Entities.AddFreeCurve(
                                    lineEntityIds[i - 1],
                                    lineEntityIds[i],
                                    radii[i],
                                    CurveParamType.Radius,
                                    false,
                                    CurveType.Compound);
                            }
                            catch (Exception ex)
                            {
                                curveWarnings.Add(string.Format("PI[{0}] R={1}: {2}", i, radii[i], ex.Message));
                            }
                        }
                    }
                }

                Alignment align = (Alignment)tr.GetObject(alignId, OpenMode.ForWrite);
                if (startingStation.HasValue)
                {
                    align.ReferencePointStation = startingStation.Value;
                }

                Dictionary<string, object> res = new Dictionary<string, object>
                {
                    { "created", true },
                    { "handle", align.Handle.ToString() },
                    { "name", align.Name },
                    { "startingStation", JsonHelper.SafeDouble(align.StartingStation) },
                    { "endingStation", JsonHelper.SafeDouble(align.EndingStation) },
                    { "length", JsonHelper.SafeDouble(align.Length) },
                    { "entityCount", align.Entities.Count },
                    { "warnings", curveWarnings }
                };

                tr.Commit();
                doc.Editor.UpdateScreen();
                return res;
            }
        }

        public static Dictionary<string, object> StationOffsetConvert(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string alignmentName = JsonHelper.RequireString(p, "alignmentName");
            List<object> xyPoints = JsonHelper.GetList(p, "xyPoints");
            List<object> stationOffsets = JsonHelper.GetList(p, "stationOffsets");

            if ((xyPoints == null || xyPoints.Count == 0) && (stationOffsets == null || stationOffsets.Count == 0))
            {
                throw new ArgumentException("Provide 'xyPoints' and/or 'stationOffsets'.");
            }

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId alignId = FindAlignmentIdByName(cdoc, tr, alignmentName);
                Alignment align = (Alignment)tr.GetObject(alignId, OpenMode.ForRead);

                List<object> xyResults = null;
                if (xyPoints != null && xyPoints.Count > 0)
                {
                    xyResults = new List<object>();
                    for (int i = 0; i < xyPoints.Count; i++)
                    {
                        Point2d pt = JsonHelper.ParsePoint2d(xyPoints[i]);
                        Dictionary<string, object> pd = xyPoints[i] as Dictionary<string, object>;
                        string label = pd != null ? JsonHelper.GetString(pd, "label", null) : null;

                        double sta = 0, off = 0;
                        bool outOfRange = false;
                        Dictionary<string, object> row = new Dictionary<string, object>
                        {
                            { "index", i },
                            { "x", JsonHelper.SafeDouble(pt.X) },
                            { "y", JsonHelper.SafeDouble(pt.Y) }
                        };
                        if (label != null) row["label"] = label;

                        try
                        {
                            align.StationOffsetAcceptOutOfRange(pt.X, pt.Y, ref sta, ref off, ref outOfRange);
                            row["station"] = JsonHelper.SafeDouble(sta);
                            row["offset"] = JsonHelper.SafeDouble(off);
                            row["outOfRange"] = outOfRange;
                        }
                        catch (Exception ex)
                        {
                            row["error"] = ex.Message;
                        }
                        xyResults.Add(row);
                    }
                }

                List<object> soResults = null;
                if (stationOffsets != null && stationOffsets.Count > 0)
                {
                    soResults = new List<object>();
                    for (int i = 0; i < stationOffsets.Count; i++)
                    {
                        Dictionary<string, object> so = stationOffsets[i] as Dictionary<string, object>;
                        if (so == null) throw new ArgumentException("Each stationOffsets item must be {station, offset}.");
                        double sta = JsonHelper.GetDouble(so, "station", 0.0);
                        double off = JsonHelper.GetDouble(so, "offset", 0.0);
                        string label = JsonHelper.GetString(so, "label", null);

                        double e = 0, n = 0, bearing = 0;
                        Dictionary<string, object> row = new Dictionary<string, object>
                        {
                            { "index", i },
                            { "station", JsonHelper.SafeDouble(sta) },
                            { "offset", JsonHelper.SafeDouble(off) }
                        };
                        if (label != null) row["label"] = label;

                        try
                        {
                            align.PointLocation(sta, off, 0.001, ref e, ref n, ref bearing);
                            row["x"] = JsonHelper.SafeDouble(e);
                            row["y"] = JsonHelper.SafeDouble(n);
                            row["bearingDeg"] = JsonHelper.SafeDouble(bearing * 180.0 / Math.PI);
                        }
                        catch (Exception ex)
                        {
                            row["error"] = ex.Message;
                        }
                        soResults.Add(row);
                    }
                }

                tr.Commit();

                Dictionary<string, object> res = new Dictionary<string, object>
                {
                    { "alignmentName", align.Name }
                };
                if (xyResults != null) res["xyToStationOffset"] = xyResults;
                if (soResults != null) res["stationOffsetToXy"] = soResults;
                return res;
            }
        }

        public static Dictionary<string, object> ListProfiles(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string alignmentName = JsonHelper.GetString(p, "alignmentName", null);
            bool includePvis = JsonHelper.GetBool(p, "includePvis", true);
            List<object> sampleStations = JsonHelper.GetList(p, "sampleStations");

            List<object> profiles = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<ObjectId> alignIds = new List<ObjectId>();
                if (!string.IsNullOrWhiteSpace(alignmentName))
                {
                    alignIds.Add(FindAlignmentIdByName(cdoc, tr, alignmentName));
                }
                else
                {
                    foreach (ObjectId aid in cdoc.GetAlignmentIds()) alignIds.Add(aid);
                }

                foreach (ObjectId aid in alignIds)
                {
                    Alignment align = tr.GetObject(aid, OpenMode.ForRead) as Alignment;
                    if (align == null) continue;

                    foreach (ObjectId pid in align.GetProfileIds())
                    {
                        Profile prof = tr.GetObject(pid, OpenMode.ForRead) as Profile;
                        if (prof == null) continue;

                        Dictionary<string, object> item = new Dictionary<string, object>
                        {
                            { "handle", prof.Handle.ToString() },
                            { "alignmentName", align.Name },
                            { "name", prof.Name },
                            { "profileType", prof.ProfileType.ToString() },
                            { "styleName", prof.StyleName ?? "" },
                            { "startingStation", JsonHelper.SafeDouble(prof.StartingStation) },
                            { "endingStation", JsonHelper.SafeDouble(prof.EndingStation) },
                            { "length", JsonHelper.SafeDouble(prof.Length) },
                            { "elevationMin", JsonHelper.SafeDouble(prof.ElevationMin) },
                            { "elevationMax", JsonHelper.SafeDouble(prof.ElevationMax) },
                            { "pviCount", prof.PVIs != null ? prof.PVIs.Count : 0 }
                        };

                        if (includePvis && prof.PVIs != null)
                        {
                            List<object> pviList = new List<object>();
                            int maxPvis = 500;
                            foreach (ProfilePVI pvi in prof.PVIs)
                            {
                                if (pviList.Count >= maxPvis) break;
                                Dictionary<string, object> pd = new Dictionary<string, object>
                                {
                                    { "station", JsonHelper.SafeDouble(pvi.Station) },
                                    { "elevation", JsonHelper.SafeDouble(pvi.Elevation) },
                                    { "pviType", pvi.PVIType.ToString() }
                                };
                                try { pd["gradeInPercent"] = JsonHelper.SafeDouble(pvi.GradeIn * 100.0); } catch { }
                                try { pd["gradeOutPercent"] = JsonHelper.SafeDouble(pvi.GradeOut * 100.0); } catch { }
                                pviList.Add(pd);
                            }
                            item["pvis"] = pviList;
                        }

                        if (sampleStations != null && sampleStations.Count > 0)
                        {
                            List<object> samples = new List<object>();
                            foreach (object sObj in sampleStations)
                            {
                                double sta = Convert.ToDouble(sObj, CultureInfo.InvariantCulture);
                                Dictionary<string, object> sr = new Dictionary<string, object>
                                {
                                    { "station", JsonHelper.SafeDouble(sta) }
                                };
                                try
                                {
                                    sr["elevation"] = JsonHelper.SafeDouble(prof.ElevationAt(sta));
                                    try { sr["gradePercent"] = JsonHelper.SafeDouble(prof.GradeAt(sta) * 100.0); } catch { }
                                }
                                catch (Exception ex)
                                {
                                    sr["error"] = ex.Message;
                                }
                                samples.Add(sr);
                            }
                            item["samples"] = samples;
                        }

                        profiles.Add(item);
                    }
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", profiles.Count },
                { "profiles", profiles }
            };
        }

        public static Dictionary<string, object> CreateSurfaceProfile(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string profileName = JsonHelper.RequireString(p, "name");
            string alignmentName = JsonHelper.RequireString(p, "alignmentName");
            string surfaceName = JsonHelper.RequireString(p, "surfaceName");
            string layerName = JsonHelper.GetString(p, "layerName", "C-PROF");
            string styleName = JsonHelper.GetString(p, "styleName", null);
            string labelSetName = JsonHelper.GetString(p, "labelSetName", null);

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId alignId = FindAlignmentIdByName(cdoc, tr, alignmentName);
                ObjectId surfId = FindSurfaceIdByName(cdoc, tr, surfaceName);
                ObjectId layerId = DrawingHandlers.EnsureLayer(db, tr, layerName, 3);
                ObjectId styleId = ResolveStyleId(cdoc.Styles.ProfileStyles, tr, styleName, "ProfileStyle");
                ObjectId labelSetId = ResolveStyleId(cdoc.Styles.LabelSetStyles.ProfileLabelSetStyles, tr, labelSetName, "ProfileLabelSetStyle");

                ObjectId profId = Profile.CreateFromSurface(profileName, alignId, surfId, layerId, styleId, labelSetId);
                Profile prof = (Profile)tr.GetObject(profId, OpenMode.ForRead);

                Dictionary<string, object> res = new Dictionary<string, object>
                {
                    { "created", true },
                    { "handle", prof.Handle.ToString() },
                    { "name", prof.Name },
                    { "alignmentName", alignmentName },
                    { "surfaceName", surfaceName },
                    { "startingStation", JsonHelper.SafeDouble(prof.StartingStation) },
                    { "endingStation", JsonHelper.SafeDouble(prof.EndingStation) },
                    { "elevationMin", JsonHelper.SafeDouble(prof.ElevationMin) },
                    { "elevationMax", JsonHelper.SafeDouble(prof.ElevationMax) },
                    { "pviCount", prof.PVIs.Count }
                };

                tr.Commit();
                doc.Editor.UpdateScreen();
                return res;
            }
        }

        public static Dictionary<string, object> CreateLayoutProfile(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);

            string profileName = JsonHelper.RequireString(p, "name");
            string alignmentName = JsonHelper.RequireString(p, "alignmentName");
            string layerName = JsonHelper.GetString(p, "layerName", "C-PROF-FG");
            string styleName = JsonHelper.GetString(p, "styleName", null);
            string labelSetName = JsonHelper.GetString(p, "labelSetName", null);
            List<object> pvisRaw = JsonHelper.GetList(p, "pvis");

            if (pvisRaw == null || pvisRaw.Count < 2)
            {
                throw new ArgumentException("Parameter 'pvis' must contain at least 2 PVI objects ({station, elevation, curveLength?}).");
            }

            List<Dictionary<string, object>> pviSpecs = new List<Dictionary<string, object>>();
            foreach (object obj in pvisRaw)
            {
                Dictionary<string, object> d = obj as Dictionary<string, object>;
                if (d == null) throw new ArgumentException("Each PVI must be an object {station, elevation, curveLength?}.");
                pviSpecs.Add(d);
            }
            pviSpecs.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return JsonHelper.GetDouble(a, "station", 0).CompareTo(JsonHelper.GetDouble(b, "station", 0));
            });

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                ObjectId alignId = FindAlignmentIdByName(cdoc, tr, alignmentName);
                ObjectId layerId = DrawingHandlers.EnsureLayer(db, tr, layerName, 1);
                ObjectId styleId = ResolveStyleId(cdoc.Styles.ProfileStyles, tr, styleName, "ProfileStyle");
                ObjectId labelSetId = ResolveStyleId(cdoc.Styles.LabelSetStyles.ProfileLabelSetStyles, tr, labelSetName, "ProfileLabelSetStyle");

                ObjectId profId = Profile.CreateByLayout(profileName, alignId, layerId, styleId, labelSetId);
                Profile prof = (Profile)tr.GetObject(profId, OpenMode.ForWrite);

                List<Point2d> pviPts = new List<Point2d>();
                foreach (Dictionary<string, object> spec in pviSpecs)
                {
                    double sta = JsonHelper.GetDouble(spec, "station", 0.0);
                    double elev = JsonHelper.GetDouble(spec, "elevation", 0.0);
                    pviPts.Add(new Point2d(sta, elev));
                }

                List<uint> tangentIds = new List<uint>();
                ProfileTangent firstTan = prof.Entities.AddFixedTangent(pviPts[0], pviPts[1]);
                tangentIds.Add(firstTan.EntityId);
                for (int i = 1; i < pviPts.Count - 1; i++)
                {
                    ProfileTangent nextTan = prof.Entities.AddFixedTangentWithPreviousEntity(
                        tangentIds[i - 1], pviPts[i], pviPts[i + 1]);
                    tangentIds.Add(nextTan.EntityId);
                }

                List<string> warnings = new List<string>();
                for (int i = 1; i < pviSpecs.Count - 1; i++)
                {
                    double curveLen = JsonHelper.GetDouble(pviSpecs[i], "curveLength", 0.0);
                    if (curveLen > 0.0)
                    {
                        try
                        {
                            double dx1 = pviPts[i].X - pviPts[i - 1].X;
                            double dx2 = pviPts[i + 1].X - pviPts[i].X;
                            double g1 = dx1 > 1e-9 ? (pviPts[i].Y - pviPts[i - 1].Y) / dx1 : 0.0;
                            double g2 = dx2 > 1e-9 ? (pviPts[i + 1].Y - pviPts[i].Y) / dx2 : 0.0;
                            VerticalCurveType vct = g2 < g1 ? VerticalCurveType.Crest : VerticalCurveType.Sag;
                            prof.Entities.AddFreeSymmetricParabolaByLength(
                                tangentIds[i - 1], tangentIds[i], vct, curveLen, false);
                        }
                        catch (Exception ex)
                        {
                            warnings.Add(string.Format("PVI[{0}] L={1}: {2}", i, curveLen, ex.Message));
                        }
                    }
                }

                Dictionary<string, object> res = new Dictionary<string, object>
                {
                    { "created", true },
                    { "handle", prof.Handle.ToString() },
                    { "name", prof.Name },
                    { "alignmentName", alignmentName },
                    { "startingStation", JsonHelper.SafeDouble(prof.StartingStation) },
                    { "endingStation", JsonHelper.SafeDouble(prof.EndingStation) },
                    { "elevationMin", JsonHelper.SafeDouble(prof.ElevationMin) },
                    { "elevationMax", JsonHelper.SafeDouble(prof.ElevationMax) },
                    { "pviCount", prof.PVIs.Count },
                    { "warnings", warnings }
                };

                tr.Commit();
                doc.Editor.UpdateScreen();
                return res;
            }
        }

        public static Dictionary<string, object> ListCorridors()
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            List<object> corridors = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId corId in cdoc.CorridorCollection)
                {
                    Corridor cor = tr.GetObject(corId, OpenMode.ForRead) as Corridor;
                    if (cor == null) continue;

                    List<object> baselines = new List<object>();
                    foreach (Baseline bl in cor.Baselines)
                    {
                        string alignName = "";
                        string profName = "";
                        if (!bl.AlignmentId.IsNull)
                        {
                            Alignment a = tr.GetObject(bl.AlignmentId, OpenMode.ForRead) as Alignment;
                            if (a != null) alignName = a.Name;
                        }
                        if (!bl.ProfileId.IsNull)
                        {
                            Profile pr = tr.GetObject(bl.ProfileId, OpenMode.ForRead) as Profile;
                            if (pr != null) profName = pr.Name;
                        }

                        List<object> regions = new List<object>();
                        foreach (BaselineRegion reg in bl.BaselineRegions)
                        {
                            string asmName = "";
                            if (!reg.AssemblyId.IsNull)
                            {
                                Assembly asm = tr.GetObject(reg.AssemblyId, OpenMode.ForRead) as Assembly;
                                if (asm != null) asmName = asm.Name;
                            }
                            regions.Add(new Dictionary<string, object>
                            {
                                { "name", reg.Name ?? "" },
                                { "assemblyName", asmName },
                                { "startStation", JsonHelper.SafeDouble(reg.StartStation) },
                                { "endStation", JsonHelper.SafeDouble(reg.EndStation) }
                            });
                        }

                        baselines.Add(new Dictionary<string, object>
                        {
                            { "name", bl.Name ?? "" },
                            { "alignmentName", alignName },
                            { "profileName", profName },
                            { "regions", regions }
                        });
                    }

                    List<string> corSurfNames = new List<string>();
                    foreach (CorridorSurface cs in cor.CorridorSurfaces)
                    {
                        corSurfNames.Add(cs.Name);
                    }

                    corridors.Add(new Dictionary<string, object>
                    {
                        { "handle", cor.Handle.ToString() },
                        { "name", cor.Name },
                        { "description", cor.Description ?? "" },
                        { "styleName", cor.StyleName ?? "" },
                        { "isOutOfDate", cor.IsOutOfDate },
                        { "rebuildAutomatic", cor.RebuildAutomatic },
                        { "baselines", baselines },
                        { "corridorSurfaces", corSurfNames }
                    });
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", corridors.Count },
                { "corridors", corridors }
            };
        }

        public static Dictionary<string, object> ListPipeNetworks()
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            List<object> networks = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId netId in cdoc.GetPipeNetworkIds())
                {
                    Network net = tr.GetObject(netId, OpenMode.ForRead) as Network;
                    if (net == null) continue;

                    List<object> pipes = new List<object>();
                    foreach (ObjectId pipeId in net.GetPipeIds())
                    {
                        Pipe pipe = tr.GetObject(pipeId, OpenMode.ForRead) as Pipe;
                        if (pipe == null) continue;

                        string startStruct = "";
                        string endStruct = "";
                        if (!pipe.StartStructureId.IsNull)
                        {
                            Structure st = tr.GetObject(pipe.StartStructureId, OpenMode.ForRead) as Structure;
                            if (st != null) startStruct = st.Name;
                        }
                        if (!pipe.EndStructureId.IsNull)
                        {
                            Structure st = tr.GetObject(pipe.EndStructureId, OpenMode.ForRead) as Structure;
                            if (st != null) endStruct = st.Name;
                        }

                        pipes.Add(new Dictionary<string, object>
                        {
                            { "handle", pipe.Handle.ToString() },
                            { "name", pipe.Name },
                            { "startPoint", JsonHelper.PointToDict(pipe.StartPoint) },
                            { "endPoint", JsonHelper.PointToDict(pipe.EndPoint) },
                            { "innerDiameterOrWidth", JsonHelper.SafeDouble(pipe.InnerDiameterOrWidth) },
                            { "outerDiameterOrWidth", JsonHelper.SafeDouble(pipe.OuterDiameterOrWidth) },
                            { "length2D", JsonHelper.SafeDouble(pipe.Length2DCenterToCenter) },
                            { "length3D", JsonHelper.SafeDouble(pipe.Length3DCenterToCenter) },
                            { "slopeRatio", JsonHelper.SafeDouble(pipe.Slope) },
                            { "slopePercent", JsonHelper.SafeDouble(pipe.Slope * 100.0) },
                            { "startStructure", startStruct },
                            { "endStructure", endStruct }
                        });
                    }

                    List<object> structures = new List<object>();
                    foreach (ObjectId sId in net.GetStructureIds())
                    {
                        Structure st = tr.GetObject(sId, OpenMode.ForRead) as Structure;
                        if (st == null) continue;
                        structures.Add(new Dictionary<string, object>
                        {
                            { "handle", st.Handle.ToString() },
                            { "name", st.Name },
                            { "location", JsonHelper.PointToDict(st.Location) },
                            { "rimElevation", JsonHelper.SafeDouble(st.RimElevation) },
                            { "sumpElevation", JsonHelper.SafeDouble(st.SumpElevation) },
                            { "sumpDepth", JsonHelper.SafeDouble(st.SumpDepth) },
                            { "diameterOrWidth", JsonHelper.SafeDouble(st.DiameterOrWidth) }
                        });
                    }

                    networks.Add(new Dictionary<string, object>
                    {
                        { "handle", net.Handle.ToString() },
                        { "name", net.Name },
                        { "description", net.Description ?? "" },
                        { "pipeCount", pipes.Count },
                        { "structureCount", structures.Count },
                        { "pipes", pipes },
                        { "structures", structures }
                    });
                }
                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", networks.Count },
                { "pipeNetworks", networks }
            };
        }

        public static Dictionary<string, object> ListFeatureLines(Dictionary<string, object> p)
        {
            Document doc = DrawingHandlers.RequireActiveDocument();
            Database db = doc.Database;
            CivilDocument cdoc = CivilDocument.GetCivilDocument(db);
            bool includeVertices = JsonHelper.GetBool(p, "includeVertices", false);
            int limit = Math.Min(1000, Math.Max(1, JsonHelper.GetInt(p, "limit", 200)));

            List<object> featureLines = new List<object>();

            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                List<KeyValuePair<string, ObjectId>> allIds = new List<KeyValuePair<string, ObjectId>>();
                foreach (ObjectId id in cdoc.GetSitelessFeatureLineIds())
                {
                    allIds.Add(new KeyValuePair<string, ObjectId>("", id));
                }
                foreach (ObjectId siteId in cdoc.GetSiteIds())
                {
                    Site site = tr.GetObject(siteId, OpenMode.ForRead) as Site;
                    if (site == null) continue;
                    foreach (ObjectId flId in site.GetFeatureLineIds())
                    {
                        allIds.Add(new KeyValuePair<string, ObjectId>(site.Name, flId));
                    }
                }

                foreach (KeyValuePair<string, ObjectId> kv in allIds)
                {
                    if (featureLines.Count >= limit) break;
                    FeatureLine fl = tr.GetObject(kv.Value, OpenMode.ForRead) as FeatureLine;
                    if (fl == null) continue;

                    Dictionary<string, object> item = new Dictionary<string, object>
                    {
                        { "handle", fl.Handle.ToString() },
                        { "name", fl.Name ?? "" },
                        { "siteName", kv.Key },
                        { "styleName", fl.StyleName ?? "" },
                        { "layer", fl.Layer },
                        { "length2D", JsonHelper.SafeDouble(fl.Length2D) },
                        { "length3D", JsonHelper.SafeDouble(fl.Length3D) },
                        { "minElevation", JsonHelper.SafeDouble(fl.MinElevation) },
                        { "maxElevation", JsonHelper.SafeDouble(fl.MaxElevation) },
                        { "minGradePercent", JsonHelper.SafeDouble(fl.MinGrade * 100.0) },
                        { "maxGradePercent", JsonHelper.SafeDouble(fl.MaxGrade * 100.0) },
                        { "pointsCount", fl.PointsCount }
                    };

                    if (includeVertices)
                    {
                        List<object> verts = new List<object>();
                        try
                        {
                            Point3dCollection pts = fl.GetPoints(FeatureLinePointType.AllPoints);
                            int take = Math.Min(pts.Count, 200);
                            for (int i = 0; i < take; i++)
                            {
                                verts.Add(JsonHelper.PointToDict(pts[i]));
                            }
                            if (pts.Count > take) item["verticesTruncated"] = true;
                        }
                        catch { }
                        item["vertices"] = verts;
                    }

                    featureLines.Add(item);
                }

                tr.Commit();
            }

            return new Dictionary<string, object>
            {
                { "count", featureLines.Count },
                { "featureLines", featureLines }
            };
        }
    }
}
