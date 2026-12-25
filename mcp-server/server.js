#!/usr/bin/env node
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { z } from "zod";
import {
  BRIDGE_HOST,
  BRIDGE_PORT,
  BUNDLE_DLL,
  isAcadRunning,
  launchCivil3D,
  pingBridge,
  sendBridgeRequest,
  tryAttachNetloadViaCom,
} from "./bridge-client.js";

const READ_ONLY_MODE = /^(1|true|yes)$/i.test(process.env.CIVIL3D_MCP_READ_ONLY || "");
const DEFAULT_EXPECTED_UNITS = (process.env.CIVIL3D_MCP_EXPECTED_UNITS || "").trim() || undefined;
const DEFAULT_EXPECTED_CRS = (process.env.CIVIL3D_MCP_EXPECTED_CRS || "").trim() || undefined;

const server = new McpServer({
  name: "civil3d-mcp-server",
  version: "1.2.0",
});

function okJson(data) {
  return {
    content: [
      {
        type: "text",
        text: JSON.stringify(data, null, 2),
      },
    ],
  };
}

function errText(err) {
  const msg = err instanceof Error ? err.message : String(err);
  return {
    isError: true,
    content: [
      {
        type: "text",
        text: JSON.stringify({ ok: false, error: msg }, null, 2),
      },
    ],
  };
}

function buildAnnotations(access) {
  switch (access) {
    case "read":
      return {
        readOnlyHint: true,
        destructiveHint: false,
        idempotentHint: true,
        openWorldHint: false,
      };
    case "destructive":
      return {
        readOnlyHint: false,
        destructiveHint: true,
        idempotentHint: false,
        openWorldHint: false,
      };
    case "session":
    case "write":
    default:
      return {
        readOnlyHint: false,
        destructiveHint: false,
        idempotentHint: false,
        openWorldHint: false,
      };
  }
}

function applyDefaultSafetyParams(args) {
  const next = { ...(args || {}) };
  if (DEFAULT_EXPECTED_UNITS && next.expectedUnits === undefined) {
    next.expectedUnits = DEFAULT_EXPECTED_UNITS;
  }
  if (DEFAULT_EXPECTED_CRS && next.expectedCoordinateSystem === undefined) {
    next.expectedCoordinateSystem = DEFAULT_EXPECTED_CRS;
  }
  return next;
}

function registerC3dTool(name, description, inputSchema, access, handler) {
  const annotations = buildAnnotations(access);
  return server.registerTool(
    name,
    {
      description,
      inputSchema,
      annotations,
    },
    async (args) => {
      if (READ_ONLY_MODE && (access === "write" || access === "destructive")) {
        return errText(
          `Blocked by CIVIL3D_MCP_READ_ONLY=true: '${name}' is a write tool. Unset CIVIL3D_MCP_READ_ONLY to enable drawing modifications.`
        );
      }
      const preparedArgs =
        access === "write" || access === "destructive" ? applyDefaultSafetyParams(args) : args;
      return handler(preparedArgs);
    }
  );
}

async function runBridgeTool(action, params = {}, timeoutMs = 45000) {
  try {
    const data = await sendBridgeRequest(action, params, timeoutMs);
    return okJson(data);
  } catch (err) {
    return errText(err);
  }
}

const FiniteNumberSchema = z.number().finite();

const Point2dSchema = z.union([
  z.tuple([FiniteNumberSchema, FiniteNumberSchema]),
  z.object({
    x: FiniteNumberSchema,
    y: FiniteNumberSchema,
    bulge: FiniteNumberSchema.optional(),
    radius: FiniteNumberSchema.optional(),
    label: z.string().optional(),
  }),
]);

const Point3dSchema = z.union([
  z.tuple([FiniteNumberSchema, FiniteNumberSchema, FiniteNumberSchema]),
  z.tuple([FiniteNumberSchema, FiniteNumberSchema]),
  z.object({
    x: FiniteNumberSchema,
    y: FiniteNumberSchema,
    z: FiniteNumberSchema.optional(),
  }),
]);

const BoundsSchema = z.object({
  minX: FiniteNumberSchema,
  minY: FiniteNumberSchema,
  maxX: FiniteNumberSchema,
  maxY: FiniteNumberSchema,
});

const WriteSafetyFields = {
  dryRun: z
    .boolean()
    .optional()
    .default(false)
    .describe(
      "If true, validates units/CRS and returns a preview without modifying the active drawing."
    ),
  expectedUnits: z
    .enum(["Meters", "Millimeters", "Feet", "Inches", "Unitless"])
    .optional()
    .describe("Optional safety guard: abort write if active drawing units do not match."),
  expectedCoordinateSystem: z
    .string()
    .min(1)
    .optional()
    .describe(
      "Optional safety guard: abort write if active drawing CoordinateSystemCode does not match (e.g. 'VN-2000', 'UTM84-48N')."
    ),
  coordinateOrder: z
    .enum(["EN", "NE"])
    .optional()
    .default("EN")
    .describe(
      "Axis order of input coordinates: 'EN' (standard CAD X=Easting, Y=Northing) or 'NE' (geodesic X=Northing, Y=Easting, auto-swapped to CAD EN)."
    ),
};

const ExecutionSafetyFields = {
  dryRun: z
    .boolean()
    .optional()
    .default(false)
    .describe(
      "If true, validates units/CRS and returns a preview without executing inside the active drawing."
    ),
  expectedUnits: z
    .enum(["Meters", "Millimeters", "Feet", "Inches", "Unitless"])
    .optional()
    .describe("Optional safety guard: abort execution if active drawing units do not match."),
  expectedCoordinateSystem: z
    .string()
    .min(1)
    .optional()
    .describe(
      "Optional safety guard: abort execution if active drawing CoordinateSystemCode does not match."
    ),
};

// ============================================================================
// 1. CONNECTION, LIFECYCLE & DRAWING MANAGEMENT
// ============================================================================

registerC3dTool(
  "c3d_status",
  "Check live connection status to Autodesk Civil 3D (process status, .NET Bridge health, active drawing, open drawings, coordinate system, units, CMDACTIVE, and active safety guard configuration).",
  {},
  "read",
  async () => {
    try {
      const safetyMeta = {
        readOnlyMode: READ_ONLY_MODE,
        defaultExpectedUnits: DEFAULT_EXPECTED_UNITS || null,
        defaultExpectedCoordinateSystem: DEFAULT_EXPECTED_CRS || null,
      };
      const proc = await isAcadRunning();
      const ping = await pingBridge(2500);
      if (!ping.reachable) {
        return okJson({
          connected: false,
          acadRunning: proc.running,
          acadPids: proc.pids,
          endpoint: `${BRIDGE_HOST}:${BRIDGE_PORT}`,
          bridgeDllPath: BUNDLE_DLL,
          ...safetyMeta,
          reason: ping.error,
          nextStep: proc.running
            ? "Civil 3D is running but bridge is not yet responding. Call c3d_launch (it will attempt automatic COM NETLOAD) or type MCPSTART inside Civil 3D."
            : "Civil 3D is not running. Call c3d_launch to open Civil 3D Metric.",
        });
      }
      const status = await sendBridgeRequest("status", {}, 15000);
      return okJson({
        ...status,
        acadRunning: proc.running,
        acadPids: proc.pids,
        endpoint: `${BRIDGE_HOST}:${BRIDGE_PORT}`,
        ...safetyMeta,
      });
    } catch (err) {
      return errText(err);
    }
  }
);

registerC3dTool(
  "c3d_launch",
  "Launch Autodesk Civil 3D Metric (or attach via COM NETLOAD if Civil 3D is already running) and wait for the in-process .NET Bridge to become ready.",
  {
    drawingPath: z
      .string()
      .optional()
      .describe("Optional absolute path to a .dwg file to open automatically."),
    profile: z
      .string()
      .optional()
      .default("<<C3D_Metric>>")
      .describe("Civil 3D profile name (default: <<C3D_Metric>>)."),
    waitForBridge: z
      .boolean()
      .optional()
      .default(true)
      .describe("Wait until the in-process .NET Bridge responds to ping."),
    timeoutSec: z
      .number()
      .int()
      .min(10)
      .max(240)
      .optional()
      .default(90)
      .describe("Maximum seconds to wait for Civil 3D startup."),
  },
  "session",
  async (args) => {
    try {
      const res = await launchCivil3D(args);
      return okJson(res);
    } catch (err) {
      return errText(err);
    }
  }
);

registerC3dTool(
  "c3d_attach_bridge",
  "If Civil 3D is already open without Civil3DMcpBridge.dll loaded, attempt to load it automatically via AutoCAD COM NETLOAD.",
  {},
  "session",
  async () => {
    try {
      const ping = await pingBridge(2000);
      if (ping.reachable) {
        return okJson({ alreadyConnected: true, bridge: ping.data });
      }
      const res = await tryAttachNetloadViaCom();
      return okJson(res);
    } catch (err) {
      return errText(err);
    }
  }
);

registerC3dTool(
  "c3d_open_drawing",
  "Open an existing .dwg file in Civil 3D (or switch focus to it if already open). Opens read-only automatically when CIVIL3D_MCP_READ_ONLY=true.",
  {
    filePath: z.string().describe("Absolute path to the .dwg file."),
    readOnly: z.boolean().optional().default(false),
  },
  "session",
  async (args) =>
    runBridgeTool(
      "open_drawing",
      READ_ONLY_MODE ? { ...args, readOnly: true } : args,
      60000
    )
);

registerC3dTool(
  "c3d_new_drawing",
  "Create a new drawing in Civil 3D using the Civil 3D Metric NCS template (or a custom .dwt template path).",
  {
    templatePath: z
      .string()
      .optional()
      .describe("Optional path to a .dwt template file. Defaults to Civil 3D Metric NCS template."),
  },
  "session",
  async (args) => runBridgeTool("new_drawing", args, 60000)
);

registerC3dTool(
  "c3d_save_drawing",
  "Save the currently active Civil 3D drawing (or Save As to a specified .dwg path).",
  {
    filePath: z
      .string()
      .optional()
      .describe("Optional destination .dwg path for Save As (required if drawing is unsaved)."),
    ...ExecutionSafetyFields,
  },
  "destructive",
  async (args) => runBridgeTool("save_drawing", args, 60000)
);

registerC3dTool(
  "c3d_zoom",
  "Zoom the active Civil 3D viewport to drawing extents, a coordinate window, a center point, or a specific entity handle.",
  {
    mode: z
      .enum(["extents", "window", "center", "entity"])
      .optional()
      .default("extents"),
    minX: FiniteNumberSchema.optional(),
    minY: FiniteNumberSchema.optional(),
    maxX: FiniteNumberSchema.optional(),
    maxY: FiniteNumberSchema.optional(),
    x: FiniteNumberSchema.optional(),
    y: FiniteNumberSchema.optional(),
    height: FiniteNumberSchema.optional(),
    handle: z.string().optional().describe("Entity hex handle when mode='entity'."),
    marginFactor: z.number().finite().min(1).max(3).optional().default(1.15),
  },
  "read",
  async (args) => runBridgeTool("zoom", args, 20000)
);

// ============================================================================
// 2. AUTOCAD INSPECTION, LAYERS, DRAWING & EDITING
// ============================================================================

registerC3dTool(
  "c3d_get_drawing_summary",
  "Get a complete summary of the active drawing: ModelSpace entity counts by class, layers, blocks, plus all Civil 3D objects (COGO points, point groups, surfaces, alignments, corridors, pipe networks, sites).",
  {},
  "read",
  async () => runBridgeTool("get_drawing_summary", {}, 30000)
);

registerC3dTool(
  "c3d_list_styles",
  "List available Civil 3D style names in the active drawing (surface, alignment, profile, label sets, point, corridor, feature line, pipe, structure styles).",
  {},
  "read",
  async () => runBridgeTool("list_styles", {}, 20000)
);

registerC3dTool(
  "c3d_list_layers",
  "List all layers in the active drawing with color, visibility, freeze/lock state, and optional entity counts.",
  {
    includeCounts: z
      .boolean()
      .optional()
      .default(false)
      .describe("If true, counts ModelSpace entities on each layer."),
  },
  "read",
  async (args) => runBridgeTool("list_layers", args, 25000)
);

registerC3dTool(
  "c3d_create_or_update_layer",
  "Create a new AutoCAD layer or update an existing layer's color, on/off, frozen, locked, or current status.",
  {
    name: z.string().describe("Layer name."),
    colorIndex: z
      .number()
      .int()
      .min(1)
      .max(255)
      .optional()
      .describe(
        "AutoCAD Color Index (1=Red, 2=Yellow, 3=Green, 4=Cyan, 5=Blue, 6=Magenta, 7=White)."
      ),
    isOff: z.boolean().optional(),
    isFrozen: z.boolean().optional(),
    isLocked: z.boolean().optional(),
    setCurrent: z.boolean().optional().default(false),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_or_update_layer", args, 20000)
);

registerC3dTool(
  "c3d_query_entities",
  "Query ModelSpace entities with optional filters (entity types, layer, text content, XY bounding box) and pagination. Returns handles, geometry, coordinates, length/area, text, and Civil 3D metadata.",
  {
    entityTypes: z
      .array(z.string())
      .optional()
      .describe(
        "Filter by class or DXF name, e.g. ['Polyline', 'Line', 'DBText', 'MText', 'CogoPoint', 'Alignment', 'TinSurface']."
      ),
    layer: z.string().optional().describe("Exact layer name filter (case-insensitive)."),
    textContains: z
      .string()
      .optional()
      .describe("Filter DBText/MText entities whose content contains this substring."),
    bounds: BoundsSchema.optional().describe("Filter entities overlapping this XY bounding box."),
    offset: z.number().int().min(0).optional().default(0),
    limit: z.number().int().min(1).max(2000).optional().default(200),
  },
  "read",
  async (args) => runBridgeTool("query_entities", args, 45000)
);

registerC3dTool(
  "c3d_get_selection",
  "Read entities currently selected (pickfirst / implied selection) by the user inside Civil 3D.",
  {
    limit: z.number().int().min(1).max(1000).optional().default(200),
  },
  "read",
  async (args) => runBridgeTool("get_selection", args, 20000)
);

registerC3dTool(
  "c3d_draw_entities",
  "Batch-create AutoCAD entities in ModelSpace inside a single atomic transaction. Supports line, polyline (2D with optional bulge/elevation), polyline3d, circle, arc, point, text, mtext, and block_insert.",
  {
    defaultLayer: z
      .string()
      .optional()
      .describe("Default layer applied to entities that do not specify one."),
    autoCreateLayers: z
      .boolean()
      .optional()
      .default(true)
      .describe("Automatically create missing layers."),
    entities: z
      .array(
        z.object({
          type: z.enum([
            "line",
            "polyline",
            "polyline3d",
            "circle",
            "arc",
            "point",
            "text",
            "mtext",
            "block_insert",
          ]),
          layer: z.string().optional(),
          colorIndex: z.number().int().min(0).max(256).optional(),
          start: Point3dSchema.optional(),
          end: Point3dSchema.optional(),
          points: z.array(z.union([Point3dSchema, Point2dSchema])).optional(),
          closed: z.boolean().optional(),
          elevation: FiniteNumberSchema.optional(),
          width: FiniteNumberSchema.optional(),
          center: Point3dSchema.optional(),
          radius: FiniteNumberSchema.optional(),
          startAngleDeg: FiniteNumberSchema.optional(),
          endAngleDeg: FiniteNumberSchema.optional(),
          position: Point3dSchema.optional(),
          content: z.string().optional(),
          height: FiniteNumberSchema.optional(),
          rotationDeg: FiniteNumberSchema.optional(),
          blockName: z.string().optional(),
          scale: FiniteNumberSchema.optional(),
          scaleX: FiniteNumberSchema.optional(),
          scaleY: FiniteNumberSchema.optional(),
          scaleZ: FiniteNumberSchema.optional(),
        })
      )
      .min(1)
      .describe("Array of entity specifications to draw."),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("draw_entities", args, 45000)
);

registerC3dTool(
  "c3d_modify_entities",
  "Batch-modify or delete AutoCAD entities by hex handle (move by dx/dy/dz, change layer, change color, update text content, or delete) inside an atomic transaction.",
  {
    handles: z.array(z.string()).min(1).describe("Array of hex entity handles."),
    delete: z.boolean().optional().default(false),
    layer: z.string().optional(),
    colorIndex: z.number().int().min(0).max(256).optional(),
    textContent: z.string().optional(),
    move: z
      .object({
        dx: FiniteNumberSchema.default(0),
        dy: FiniteNumberSchema.default(0),
        dz: FiniteNumberSchema.default(0),
      })
      .optional(),
    ...WriteSafetyFields,
  },
  "destructive",
  async (args) => runBridgeTool("modify_entities", args, 30000)
);

// ============================================================================
// 3. CIVIL 3D COGO POINTS & POINT GROUPS
// ============================================================================

registerC3dTool(
  "c3d_list_cogo_points",
  "List and filter Civil 3D COGO Points (by point group, raw description wildcard, elevation range, XY bounds, with pagination).",
  {
    pointGroupName: z
      .string()
      .optional()
      .describe("Filter to points belonging to this Point Group."),
    rawDescriptionPattern: z
      .string()
      .optional()
      .describe("Substring or wildcard filter (e.g. 'TN*', 'EG', 'TIM*')."),
    minElevation: FiniteNumberSchema.optional(),
    maxElevation: FiniteNumberSchema.optional(),
    bounds: BoundsSchema.optional(),
    offset: z.number().int().min(0).optional().default(0),
    limit: z.number().int().min(1).max(5000).optional().default(200),
  },
  "read",
  async (args) => runBridgeTool("list_cogo_points", args, 45000)
);

registerC3dTool(
  "c3d_create_cogo_points",
  "Batch-create Civil 3D COGO Points from an inline JSON array OR directly from a CSV/TXT survey file (PENZD, PNEZD, ENZD, NEZD, ENZ, NEZ).",
  {
    points: z
      .array(
        z.object({
          x: FiniteNumberSchema.describe("Easting (X) when coordinateOrder='EN', or Northing when 'NE'."),
          y: FiniteNumberSchema.describe("Northing (Y) when coordinateOrder='EN', or Easting when 'NE'."),
          z: FiniteNumberSchema.describe("Elevation (Z)"),
          rawDescription: z.string().optional(),
          pointName: z.string().optional(),
          pointNumber: z.number().int().positive().optional(),
        })
      )
      .optional()
      .describe("Inline array of COGO point definitions."),
    csvPath: z
      .string()
      .optional()
      .describe("Absolute path to CSV/TXT survey point file (alternative to inline points)."),
    format: z
      .enum(["PENZD", "PNEZD", "ENZD", "NEZD", "ENZ", "NEZ", "XYZD", "XYZ"])
      .optional()
      .default("PENZD"),
    delimiter: z.string().optional().default(","),
    skipHeader: z.boolean().optional().default(false),
    updatePointGroups: z.boolean().optional().default(true),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_cogo_points", args, 90000)
);

registerC3dTool(
  "c3d_list_point_groups",
  "List all Civil 3D Point Groups with point counts, status, and include/exclude query rules.",
  {},
  "read",
  async () => runBridgeTool("list_point_groups", {}, 25000)
);

registerC3dTool(
  "c3d_create_point_group",
  "Create a Civil 3D Point Group with standard include/exclude query rules (raw descriptions, point numbers, names, elevations, or all points).",
  {
    name: z.string().describe("New Point Group name."),
    description: z.string().optional(),
    includeAllPoints: z.boolean().optional().default(false),
    includeRawDescriptions: z
      .string()
      .optional()
      .describe("Comma-separated raw description patterns, e.g. 'TN*,MIA*'."),
    excludeRawDescriptions: z.string().optional(),
    includeNumbers: z.string().optional().describe("Number ranges, e.g. '1-100,205'."),
    excludeNumbers: z.string().optional(),
    includeNames: z.string().optional(),
    includeElevations: z.string().optional(),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_point_group", args, 30000)
);

// ============================================================================
// 4. CIVIL 3D SURFACES (TIN & VOLUME SURFACES)
// ============================================================================

registerC3dTool(
  "c3d_list_surfaces",
  "List all Civil 3D Surfaces (TIN, Grid, Volume) with elevation statistics, XY extents, point/triangle counts, and cut/fill volumes.",
  {},
  "read",
  async () => runBridgeTool("list_surfaces", {}, 30000)
);

registerC3dTool(
  "c3d_create_tin_surface",
  "Create a Civil 3D TIN Surface and optionally build it from Point Groups, direct XYZ points, breakline handles, and/or contour handles.",
  {
    name: z.string().describe("Name of the new TIN Surface (e.g. 'EG_TuNhien')."),
    description: z.string().optional(),
    styleName: z
      .string()
      .optional()
      .describe("Optional Surface style name (defaults to first available style)."),
    layerName: z.string().optional(),
    pointGroupNames: z
      .array(z.string())
      .optional()
      .describe("Point Group names to add to the surface definition."),
    points: z.array(Point3dSchema).optional().describe("Direct [x, y, z] vertices to add to the TIN."),
    breaklineHandles: z
      .array(z.string())
      .optional()
      .describe("Hex handles of 3D polylines / feature lines to add as standard breaklines."),
    contourHandles: z
      .array(z.string())
      .optional()
      .describe("Hex handles of elevated polylines to add as contours."),
    midOrdinateDistance: z.number().finite().positive().optional().default(0.1),
    maximumDistance: z.number().finite().min(0).optional().default(0),
    weedingDistance: z.number().finite().min(0).optional().default(0),
    weedingAngle: z.number().finite().min(0).optional().default(0),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_tin_surface", args, 90000)
);

registerC3dTool(
  "c3d_sample_surface_elevation",
  "Batch-query elevation, slope (ratio & %), and slope direction (degrees) on a named Civil 3D Surface at any list of (X, Y) points.",
  {
    surfaceName: z.string().describe("Target Civil 3D Surface name."),
    points: z
      .array(Point2dSchema)
      .min(1)
      .describe("Array of [x, y] or {x, y, label?} points to sample."),
    includeSlope: z.boolean().optional().default(true),
  },
  "read",
  async (args) => runBridgeTool("sample_surface_elevation", args, 45000)
);

registerC3dTool(
  "c3d_create_volume_surface",
  "Create a Civil 3D TIN Volume Surface comparing Base Surface vs Comparison Surface and return Cut, Fill, and Net volumes.",
  {
    name: z.string().describe("Name for the new Volume Surface (e.g. 'VOL_DaoDap')."),
    baseSurfaceName: z.string().describe("Existing/base surface name (e.g. EG)."),
    comparisonSurfaceName: z.string().describe("Design/comparison surface name (e.g. FG)."),
    styleName: z.string().optional(),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_volume_surface", args, 90000)
);

// ============================================================================
// 5. CIVIL 3D ALIGNMENTS, PROFILES, CORRIDORS, PIPE NETWORKS & FEATURE LINES
// ============================================================================

registerC3dTool(
  "c3d_list_alignments",
  "List all Civil 3D Alignments (both siteless and site-based) with station range, length, style, profiles, and sample line groups.",
  {},
  "read",
  async () => runBridgeTool("list_alignments", {}, 30000)
);

registerC3dTool(
  "c3d_get_alignment_geometry",
  "Extract full horizontal geometry of a named Alignment in station order (tangents, circular curves with R/Delta/T/E/L, spirals) and optional station sampling.",
  {
    alignmentName: z.string().describe("Name of the Alignment."),
    sampleInterval: z
      .number()
      .finite()
      .min(0)
      .optional()
      .default(0)
      .describe(
        "If > 0, sample centerline (station, X, Y, bearingDeg) at this interval in meters (e.g. 20)."
      ),
  },
  "read",
  async (args) => runBridgeTool("get_alignment_geometry", args, 45000)
);

registerC3dTool(
  "c3d_create_alignment",
  "Create a Civil 3D Alignment either from an existing Polyline handle OR from a list of PI vertices [{x, y, radius?}] with optional horizontal circular curves.",
  {
    name: z.string().describe("Alignment name (e.g. 'Tuyen_01')."),
    polylineHandle: z.string().optional().describe("Hex handle of an existing Polyline to convert."),
    eraseExisting: z.boolean().optional().default(false),
    addCurvesBetweenTangents: z.boolean().optional().default(false),
    points: z
      .array(
        z.object({
          x: FiniteNumberSchema,
          y: FiniteNumberSchema,
          radius: z
            .number()
            .finite()
            .min(0)
            .optional()
            .describe("Optional horizontal curve radius at this interior PI."),
        })
      )
      .min(2)
      .optional()
      .describe("PI vertices [{x, y, radius?}] to construct tangents and free curves."),
    startingStation: FiniteNumberSchema.optional().describe("Starting station value (e.g. 0 or 1000)."),
    siteName: z.string().optional().describe("Optional Site name (omit for siteless alignment)."),
    layerName: z.string().optional().default("C-ROAD"),
    styleName: z.string().optional(),
    labelSetName: z.string().optional(),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_alignment", args, 45000)
);

registerC3dTool(
  "c3d_station_offset_convert",
  "Batch-convert between (X, Y) coordinates and (Station, Offset) along a named Civil 3D Alignment in either or both directions.",
  {
    alignmentName: z.string().describe("Target Alignment name."),
    xyPoints: z
      .array(Point2dSchema)
      .optional()
      .describe("List of [x, y] or {x, y, label?} points to convert into (station, offset)."),
    stationOffsets: z
      .array(
        z.object({
          station: FiniteNumberSchema,
          offset: FiniteNumberSchema.default(0),
          label: z.string().optional(),
        })
      )
      .optional()
      .describe("List of {station, offset, label?} to convert into (X, Y, bearingDeg)."),
  },
  "read",
  async (args) => runBridgeTool("station_offset_convert", args, 30000)
);

registerC3dTool(
  "c3d_list_profiles",
  "List Profiles (EG/FG) on an Alignment (or all Alignments) with PVIs, grades, elevation min/max, and optional elevation/grade sampling at stations.",
  {
    alignmentName: z.string().optional().describe("Optional Alignment name filter."),
    includePvis: z.boolean().optional().default(true),
    sampleStations: z
      .array(FiniteNumberSchema)
      .optional()
      .describe("Optional array of stations to evaluate profile elevation & grade %."),
  },
  "read",
  async (args) => runBridgeTool("list_profiles", args, 30000)
);

registerC3dTool(
  "c3d_create_surface_profile",
  "Create a Civil 3D Surface Profile (EG - existing ground) along an Alignment sampled from a Surface.",
  {
    name: z.string().describe("New Profile name (e.g. 'EG_Tuyen01')."),
    alignmentName: z.string(),
    surfaceName: z.string(),
    layerName: z.string().optional().default("C-PROF"),
    styleName: z.string().optional(),
    labelSetName: z.string().optional(),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_surface_profile", args, 45000)
);

registerC3dTool(
  "c3d_create_layout_profile",
  "Create a Civil 3D Layout Profile (FG - design profile) along an Alignment from PVIs [{station, elevation, curveLength?}] with optional symmetric parabolic vertical curves.",
  {
    name: z.string().describe("New Layout Profile name (e.g. 'FG_Tuyen01')."),
    alignmentName: z.string(),
    pvis: z
      .array(
        z.object({
          station: FiniteNumberSchema,
          elevation: FiniteNumberSchema,
          curveLength: z
            .number()
            .finite()
            .min(0)
            .optional()
            .describe("Optional symmetric parabolic vertical curve length (m) at interior PVIs."),
        })
      )
      .min(2),
    layerName: z.string().optional().default("C-PROF-FG"),
    styleName: z.string().optional(),
    labelSetName: z.string().optional(),
    ...WriteSafetyFields,
  },
  "write",
  async (args) => runBridgeTool("create_layout_profile", args, 45000)
);

registerC3dTool(
  "c3d_list_corridors",
  "List Civil 3D Corridors with baselines, alignments, profiles, regions, assemblies, and corridor surfaces.",
  {},
  "read",
  async () => runBridgeTool("list_corridors", {}, 30000)
);

registerC3dTool(
  "c3d_list_pipe_networks",
  "List Civil 3D Gravity Pipe Networks with all pipes (start/end coordinates, diameter, slope %, length, connected structures) and structures (rim/sump elevation, depth, coordinates).",
  {},
  "read",
  async () => runBridgeTool("list_pipe_networks", {}, 30000)
);

registerC3dTool(
  "c3d_list_feature_lines",
  "List Civil 3D Feature Lines (siteless and inside Sites) with 2D/3D lengths, elevation & grade ranges, and optional 3D vertices.",
  {
    includeVertices: z.boolean().optional().default(false),
    limit: z.number().int().min(1).max(1000).optional().default(200),
  },
  "read",
  async (args) => runBridgeTool("list_feature_lines", args, 30000)
);

// ============================================================================
// 6. POWER TOOLS: AUTOLISP, COMMANDS & VIEWPORT SCREENSHOT
// ============================================================================

registerC3dTool(
  "c3d_run_lisp",
  "Evaluate an AutoLISP/Visual LISP expression and/or load an external .lsp file inside the active Civil 3D drawing, capturing its return value or error safely.",
  {
    expression: z
      .string()
      .optional()
      .describe("AutoLISP expression to evaluate, e.g. '(getvar \"CLAYER\")' or '(+ 10 20)'."),
    filePath: z
      .string()
      .optional()
      .describe("Optional absolute path to a .lsp file to load before evaluating expression."),
    waitForResult: z.boolean().optional().default(true),
    timeoutMs: z.number().int().min(1000).max(120000).optional().default(20000),
    ...ExecutionSafetyFields,
  },
  "destructive",
  async (args) => runBridgeTool("run_lisp", args, (args.timeoutMs || 20000) + 5000)
);

registerC3dTool(
  "c3d_send_command",
  "Send a raw AutoCAD / Civil 3D command string asynchronously to the active drawing command line.",
  {
    command: z.string().describe("Command string to execute (e.g. '_REGENALL' or '_AUDIT Y')."),
    echo: z.boolean().optional().default(true),
    appendNewline: z.boolean().optional().default(true),
    ...ExecutionSafetyFields,
  },
  "destructive",
  async (args) => runBridgeTool("send_command", args, 15000)
);

registerC3dTool(
  "c3d_export_view_image",
  "Capture the current Civil 3D viewport directly as a PNG image so it can be visually inspected.",
  {
    outputPath: z
      .string()
      .optional()
      .describe("Optional absolute output .png path (defaults to a file in Windows temp folder)."),
    width: z.number().int().min(320).max(3840).optional().default(1280),
    height: z.number().int().min(240).max(2160).optional().default(720),
  },
  "read",
  async (args) => runBridgeTool("export_view_image", args, 30000)
);

// ============================================================================
// MCP RESOURCES
// ============================================================================

server.resource("civil3d-status", "civil3d://status", async (uri) => {
  try {
    const data = await sendBridgeRequest("status", {}, 15000);
    return {
      contents: [
        {
          uri: uri.href,
          mimeType: "application/json",
          text: JSON.stringify(
            {
              ...data,
              readOnlyMode: READ_ONLY_MODE,
              defaultExpectedUnits: DEFAULT_EXPECTED_UNITS || null,
              defaultExpectedCoordinateSystem: DEFAULT_EXPECTED_CRS || null,
            },
            null,
            2
          ),
        },
      ],
    };
  } catch (err) {
    return {
      contents: [
        {
          uri: uri.href,
          mimeType: "application/json",
          text: JSON.stringify(
            {
              connected: false,
              readOnlyMode: READ_ONLY_MODE,
              error: err.message,
            },
            null,
            2
          ),
        },
      ],
    };
  }
});

server.resource("civil3d-summary", "civil3d://summary", async (uri) => {
  try {
    const data = await sendBridgeRequest("get_drawing_summary", {}, 30000);
    return {
      contents: [
        {
          uri: uri.href,
          mimeType: "application/json",
          text: JSON.stringify(data, null, 2),
        },
      ],
    };
  } catch (err) {
    return {
      contents: [
        {
          uri: uri.href,
          mimeType: "application/json",
          text: JSON.stringify({ connected: false, error: err.message }, null, 2),
        },
      ],
    };
  }
});

async function main() {
  const transport = new StdioServerTransport();
  await server.connect(transport);
  console.error(
    `[civil3d-mcp-server] MCP stdio server v1.2.0 started (target bridge: ${BRIDGE_HOST}:${BRIDGE_PORT}, readOnly=${READ_ONLY_MODE})`
  );
}

main().catch((err) => {
  console.error("[civil3d-mcp-server] Fatal startup error:", err);
  process.exit(1);
});
