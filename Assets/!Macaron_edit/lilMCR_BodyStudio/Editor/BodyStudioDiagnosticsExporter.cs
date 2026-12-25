using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using liltoon_MCR;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Rendering;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace lilMCR.BodyStudio
{
    [Serializable]
    public sealed class BodyStudioEnvironmentDiag
    {
        public string unityVersion = "";
        public string platform = "";
        public string graphicsDeviceType = "";
        public int graphicsShaderLevel;
        public bool supportsComputeShaders;
        public string activeColorSpace = "";
        public bool isScriptableRenderPipeline;
    }

    [Serializable]
    public sealed class BodyStudioPackageMatrixDiag
    {
        public string unity = "";
        public string ndmf = "not_installed";
        public string modularAvatar = "not_installed";
        public string aao = "not_installed";
        public string vrcsdk = "not_installed";
        public string lilToon = "not_installed";
        public string lilMCR = "unknown";
    }

    [Serializable]
    public sealed class BodyStudioHumanoidDiag
    {
        public bool isHumanoid;
        public int totalStandardBones;
        public int mappedStandardBoneCount;
        public float completenessRatio;
        public int requiredCoreBoneCount;
        public int mappedCoreBoneCount;
        public float coreCompletenessRatio;
        public List<string> mappedHumanoidBones = new List<string>();
        public List<string> missingCoreOrTorsoBones = new List<string>();
        public int leftBreastBoneCount;
        public int rightBreastBoneCount;
        public int leftHipAuxBoneCount;
        public int rightHipAuxBoneCount;
        public int leftFingerBoneCount;
        public int rightFingerBoneCount;
        public List<string> detectedAuxiliaryBones = new List<string>();
    }

    [Serializable]
    public sealed class BodyStudioComponentCountsDiag
    {
        public int dollarGuidBoneCount;
        public int preMaMergeDuplicateBoneCount;
        public int mergedDuplicateBoneCount;
        public int physBoneCount;
        public int physBoneColliderCount;
        public int contactReceiverCount;
        public int contactSenderCount;
        public int totalContactCount;
        public int unityConstraintCount;
        public int vrcConstraintCount;
        public int totalConstraintCount;
        public int maMergeArmatureCount;
        public int maBoneProxyCount;
        public int maScaleAdjusterCount;
        public int maFloorAdjusterCount;
    }

    [Serializable]
    public sealed class BodyStudioClothLayerTelemetryDiag
    {
        public string rendererName = "";
        public int vertexCount;
        public int weldedVertexCount;
        public int activeSetIterations;
        public int pcgIterations;
        public float initialResidualNorm;
        public float finalResidualNorm;
        public float relativeResidual;
        public bool converged;
        public bool usedFallback;
        public float maxEdgeStrain;
        public int preSolveNegativeClearanceVertexCount;
        public int negativeClearanceVertexCount;
    }

    [Serializable]
    public sealed class BodyStudioPipelineTelemetryDiag
    {
        public string source = "LiveEditorDryRun";
        public double pass0Ms;
        public double pass1Ms;
        public double pass2Ms;
        public double totalMs;
        public bool clothSolverEnabled;
        public int evaluatedLayerCount;
        public int totalClothVertices;
        public int totalActiveSetIterations;
        public int totalPcgIterations;
        public int maxLayerPcgIterations;
        public float maxRelativeResidual;
        public bool allLayersConverged = true;
        public bool anyLayerUsedFallback;
        public float maxEdgeStrain = 1f;
        public int preSolveNegativeClearanceVertexCount;
        public int negativeClearanceVertexCount;
        public List<BodyStudioClothLayerTelemetryDiag> clothLayers = new List<BodyStudioClothLayerTelemetryDiag>();
    }

    [Serializable]
    public sealed class BodyStudioRendererDiag
    {
        public string rendererName = "";
        public string rendererType = "";
        public string role = "";
        public bool activeInHierarchy;
        public bool enabled;
        public int vertexCount;
        public int subMeshCount;
        public int boneCount;
        public int totalBlendShapeCount;
        public List<string> materials = new List<string>();
        public List<string> activeBlendShapes = new List<string>();
    }

    [Serializable]
    public sealed class BodyStudioDoctorIssueDiag
    {
        public string severity = "";
        public string code = "";
        public string contextObject = "";
    }

    [Serializable]
    public sealed class BodyStudioCircumferenceSummaryDiag
    {
        public bool isValid;
        public float bustCm;
        public float underbustCm;
        public float waistCm;
        public float hipCm;
        public float thighCm;
    }

    [Serializable]
    public sealed class BodyStudioSettingsSummaryDiag
    {
        public bool hasAttachedComponent;
        public bool clothEnabled;
        public float epsilonMin;
        public float dCap;
        public float laplacianStiffness;
        public float contactWeight;
        public float creaseMinDeg;
        public float creaseMaxDeg;
        public float maxEdgeStrain;
        public bool multiLayerOrdering;
        public bool autoDetectRigidIslands;
        public bool respectActiveBlendShapes;
        public int excludedRendererCount;
        public int bodyReferenceOverrideCount;
        public int rigidSubMeshLockCount;
        public BodyProtectionSettings protection = BodyProtectionSettings.Default();
        public bool toggleEnabled;
        public string toggleMode = "";
        public string toggleParameterPrefix = "";
        public string toggleMenuDisplayName = "";
        public bool toggleSaved;
        public bool toggleDefaultToCustom;
        public int toggleDefaultPresetIndex;
        public List<string> togglePresetNames = new List<string>();
    }

    [Serializable]
    public sealed class BodyStudioDiagnosticReport
    {
        public int schemaVersion = 1;
        public string exportedAtUtc = "";
        public bool anonymized = true;
        public string avatarName = "";
        public int totalTransformCount;
        public int totalRendererCount;
        public BodyStudioEnvironmentDiag environment = new BodyStudioEnvironmentDiag();
        public BodyStudioPackageMatrixDiag packages = new BodyStudioPackageMatrixDiag();
        public BodyStudioHumanoidDiag humanoid = new BodyStudioHumanoidDiag();
        public BodyStudioComponentCountsDiag componentCounts = new BodyStudioComponentCountsDiag();
        public BodyStudioPipelineTelemetryDiag pipeline = new BodyStudioPipelineTelemetryDiag();
        public BodyStudioCircumferenceSummaryDiag circumferences = new BodyStudioCircumferenceSummaryDiag();
        public List<BodyStudioDoctorIssueDiag> doctorIssues = new List<BodyStudioDoctorIssueDiag>();
        public List<BodyStudioRendererDiag> renderers = new List<BodyStudioRendererDiag>();
        public BodyStudioSettingsSummaryDiag settings = new BodyStudioSettingsSummaryDiag();
        public BodyStudioPresetData preset = new BodyStudioPresetData();
        public List<string> diagnosticNotes = new List<string>();
    }

    /// <summary>
    /// BS-A5 Anonymized Diagnostic Flight Recorder for lilMCR Body Studio.
    /// Exports pure JSON diagnostic telemetry without any Mesh/Texture/FBX binary payloads,
    /// without creating Unity assets, and with strict OS path/user/machine sanitization and
    /// deterministic custom name anonymization (default ON).
    /// </summary>
    public static class BodyStudioDiagnosticsExporter
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private const string PathTailWithSpacesPattern =
            @"(?:[^""'<>|\r\n\\/]{1,120}(?:\\\\|[\\/]))*"
            + @"(?:[^\s""'<>|\r\n\\/:]+(?:[ \t]+[^\s""'<>|\r\n\\/:]+){0,8}\.[A-Za-z0-9]{1,12}\b"
            + @"|[^\s""'<>|\r\n\\/]*(?:[ \t]+[^\s""'<>|\r\n\\/:]+){0,8}(?=$|[\r\n""'<>|:]|\\+"")"
            + @"|[^\s""'<>|\r\n\\]*)";

        private const string QuotedPathPrefixPattern =
            @"(?:<(?:Assets|ProjectRoot|AppData|TempCache|ConsoleLog|TempDir|UserDir|SystemData)>(?:\\\\|[\\/])?"
            + @"|[A-Za-z]:(?:\\\\|[\\/])"
            + @"|(?<![A-Za-z]:)(?:\\\\\\\\|\\\\)[A-Za-z0-9_.\-]+(?:\\\\|[\\/])"
            + @"|/(?:Users|home|private/var|var/folders|tmp|mnt/[A-Za-z]|Volumes)(?:/|(?=['""\\])))";

        private static readonly Regex JsonEscapedQuotedPathRegex = new Regex(
            @"\\""" + QuotedPathPrefixPattern + @"(?:[^""\\\r\n]|\\[^""\r\n])*\\""",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex SingleQuotedPathRegex = new Regex(
            @"'" + QuotedPathPrefixPattern + @"[^'\r\n]*'",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DoubleQuotedPathRegex = new Regex(
            @"""" + QuotedPathPrefixPattern + @"(?:[^""\\\r\n]|\\[^""\r\n])*""",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex RedactedRootSubpathRegex = new Regex(
            @"<(?:Assets|ProjectRoot|AppData|TempCache|ConsoleLog|TempDir|UserDir|SystemData)>(?:\\\\|[\\/])"
            + PathTailWithSpacesPattern,
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex WindowsDrivePathRegex = new Regex(
            @"[A-Za-z]:(?:\\\\|[\\/])" + PathTailWithSpacesPattern,
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex UncPathRegex = new Regex(
            @"(?<![A-Za-z]:)(?:\\\\\\\\|\\\\)[A-Za-z0-9_.\-]+(?:\\\\|[\\/])" + PathTailWithSpacesPattern,
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PosixUserPathRegex = new Regex(
            @"/(?:Users|home|private/var|var/folders|tmp|mnt/[A-Za-z]|Volumes)(?:/" + PathTailWithSpacesPattern + @")?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ReadmeBadgeVersionRegex = new Regex(
            @"badge/version-(v[0-9]+\.[0-9]+\.[0-9]+)-",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex PackageJsonVersionRegex = new Regex(
            @"""version""\s*:\s*""([^""]+)""",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly HumanBodyBones[] CoreRequiredHumanBones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.Neck,
            HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot,
        };

        private static readonly HumanBodyBones[] OptionalTorsoLimbBones =
        {
            HumanBodyBones.UpperChest,
            HumanBodyBones.LeftShoulder,
            HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftToes,
            HumanBodyBones.RightToes,
        };

        private static readonly HashSet<string> VrcConstraintTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "VRCParentConstraint",
            "VRCRotationConstraint",
            "VRCPositionConstraint",
            "VRCScaleConstraint",
            "VRCAimConstraint",
            "VRCLookAtConstraint",
        };

        // Optional build-time recording hooks (usable by NDMF passes in Wave 1.5 integration).
        private static int s_recordedAvatarInstanceId;
        private static bool s_hasRecordedBuildTimings;
        private static double s_recordedPass0Ms;
        private static double s_recordedPass1Ms;
        private static double s_recordedPass2Ms;
        private static readonly List<BodyStudioClothLayerTelemetryDiag> s_recordedClothLayers =
            new List<BodyStudioClothLayerTelemetryDiag>();

        private static bool s_ndmfRegResolved;
        private static System.Reflection.MethodInfo s_ndmfGetRefMethod;
        private static System.Reflection.PropertyInfo s_ndmfRefObjProp;
        private static System.Reflection.FieldInfo s_ndmfRefObjField;

        private static int ResolveCanonicalAvatarId(GameObject avatarRoot)
        {
            if (avatarRoot == null) return 0;
            if (!s_ndmfRegResolved)
            {
                s_ndmfRegResolved = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type regType = asm.GetType("nadena.dev.ndmf.ObjectRegistry");
                    if (regType == null) continue;
                    s_ndmfGetRefMethod = regType.GetMethod(
                        "GetReference",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
                        null,
                        new[] { typeof(UnityEngine.Object) },
                        null);
                    if (s_ndmfGetRefMethod != null)
                    {
                        Type refType = s_ndmfGetRefMethod.ReturnType;
                        s_ndmfRefObjProp = refType.GetProperty("Object", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        if (s_ndmfRefObjProp == null)
                            s_ndmfRefObjField = refType.GetField("Object", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                        break;
                    }
                }
            }
            if (s_ndmfGetRefMethod != null)
            {
                try
                {
                    object objRef = s_ndmfGetRefMethod.Invoke(null, new object[] { avatarRoot });
                    if (objRef != null)
                    {
                        UnityEngine.Object orig = (s_ndmfRefObjProp != null
                            ? s_ndmfRefObjProp.GetValue(objRef, null)
                            : (s_ndmfRefObjField != null ? s_ndmfRefObjField.GetValue(objRef) : null)) as UnityEngine.Object;
                        if (orig != null) return orig.GetInstanceID();
                    }
                }
                catch { }
            }
            return avatarRoot.GetInstanceID();
        }

        public static void ClearRecordedTelemetry()
        {
            s_recordedAvatarInstanceId = 0;
            s_hasRecordedBuildTimings = false;
            s_recordedPass0Ms = 0.0;
            s_recordedPass1Ms = 0.0;
            s_recordedPass2Ms = 0.0;
            s_recordedClothLayers.Clear();
        }

        private static bool MatchesRecordedAvatar(GameObject avatarRoot)
        {
            if (avatarRoot == null || s_recordedAvatarInstanceId == 0) return false;
            return s_recordedAvatarInstanceId == ResolveCanonicalAvatarId(avatarRoot);
        }

        public static void RecordPassTiming(GameObject avatarRoot, int passIndex, double elapsedMs)
        {
            int id = ResolveCanonicalAvatarId(avatarRoot);
            if (id != 0 && s_recordedAvatarInstanceId != id)
            {
                ClearRecordedTelemetry();
                s_recordedAvatarInstanceId = id;
            }
            else if (passIndex == 0)
            {
                s_recordedPass1Ms = 0.0;
                s_recordedPass2Ms = 0.0;
                s_recordedClothLayers.Clear();
            }
            s_hasRecordedBuildTimings = true;
            double clamped = Math.Max(0.0, elapsedMs);
            if (passIndex == 0) s_recordedPass0Ms = clamped;
            else if (passIndex == 1) s_recordedPass1Ms = clamped;
            else if (passIndex == 2) s_recordedPass2Ms = clamped;
        }

        public static void RecordClothFitLayerTelemetry(GameObject avatarRoot, BodyStudioClothLayerTelemetryDiag layer)
        {
            if (layer == null) return;
            int id = ResolveCanonicalAvatarId(avatarRoot);
            if (id != 0 && s_recordedAvatarInstanceId != id)
            {
                ClearRecordedTelemetry();
                s_recordedAvatarInstanceId = id;
            }
            s_recordedClothLayers.Add(layer);
        }

        /// <summary>
        /// Opens SaveFilePanel (defaulting outside Assets/) and saves the sanitized UTF-8 diagnostic JSON.
        /// Never creates or imports Unity assets.
        /// </summary>
        public static bool PromptAndExport(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyStudioDraft draft,
            bool anonymizeNames,
            out string savedFileName,
            out string errorMessage)
        {
            savedFileName = null;
            errorMessage = null;

            string initialDir = GetDefaultExportDirectoryOutsideAssets();
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string defaultFileName = "lilMCR_BodyStudio_Diag_" + stamp;

            string chosenPath = EditorUtility.SaveFilePanel(
                BodyStudioLocalization.T("匯出診斷報告 (.json)"),
                initialDir,
                defaultFileName,
                "json");

            if (string.IsNullOrWhiteSpace(chosenPath))
                return false;

            if (BodyStudioUserPresetStore.ToAssetPath(chosenPath) != null)
            {
                errorMessage = BodyStudioLocalization.T("為避免產生多餘的 Unity 資產，請將診斷報告儲存於 Assets 資料夾以外的位置。");
                return false;
            }

            if (!WriteReportToFile(avatarRoot, studio, draft, chosenPath, anonymizeNames, out errorMessage))
                return false;

            savedFileName = Path.GetFileName(chosenPath);
            return true;
        }

        public static bool WriteReportToFile(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyStudioDraft draft,
            string fullOutputPath,
            bool anonymizeNames,
            out string errorMessage)
        {
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(fullOutputPath))
            {
                errorMessage = "Output file path is empty.";
                return false;
            }

            if (BodyStudioUserPresetStore.ToAssetPath(fullOutputPath) != null)
            {
                errorMessage = BodyStudioLocalization.T("為避免產生多餘的 Unity 資產，請將診斷報告儲存於 Assets 資料夾以外的位置。");
                return false;
            }

            try
            {
                string json = BuildReportJson(avatarRoot, studio, draft, anonymizeNames, prettyPrint: true);
                string parentDir = Path.GetDirectoryName(fullOutputPath);
                if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    Directory.CreateDirectory(parentDir);

                File.WriteAllText(fullOutputPath, json, Utf8NoBom);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = SanitizeText(ex.Message);
                return false;
            }
        }

        public static string BuildReportJson(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyStudioDraft draft,
            bool anonymizeNames = true,
            bool prettyPrint = true)
        {
            BodyStudioDiagnosticReport report = BuildReport(avatarRoot, studio, draft, anonymizeNames);
            SanitizeReportInPlace(report);
            // Only value fields are sanitized via SanitizeReportInPlace; do not scrub the serialized JSON
            // string itself or short OS usernames (e.g. "li") will corrupt schema keys such as "pipeline".
            string clean = JsonUtility.ToJson(report, prettyPrint);
            clean = clean.Replace("\r\n", "\n").Replace("\r", "\n");
            if (!clean.EndsWith("\n", StringComparison.Ordinal))
                clean += "\n";
            return clean;
        }

        public static BodyStudioDiagnosticReport BuildReport(
            GameObject avatarRoot,
            MacaronBodyStudio studio,
            BodyStudioDraft draft,
            bool anonymizeNames = true)
        {
            var report = new BodyStudioDiagnosticReport
            {
                schemaVersion = 1,
                exportedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                anonymized = anonymizeNames,
                environment = BuildEnvironmentInfo(),
                packages = BuildPackageMatrix(),
            };

            BodyStudioDraft effectiveDraft = draft != null
                ? draft.Clone()
                : (studio != null ? BodyStudioDraft.FromComponent(studio) : BodyStudioDraft.Default());
            effectiveDraft.Clamp();

            var anonymizer = new NameAnonymizer(avatarRoot, effectiveDraft, studio, anonymizeNames);

            if (avatarRoot == null)
            {
                report.avatarName = "None";
                PopulateSettingsAndPreset(report, studio, effectiveDraft, anonymizer, anonymizeNames);
                return report;
            }

            report.avatarName = anonymizer.MapAvatar(avatarRoot);
            Transform[] allTransforms = avatarRoot.GetComponentsInChildren<Transform>(true);
            Renderer[] allSceneRenderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            report.totalTransformCount = allTransforms != null ? allTransforms.Length : 0;
            report.totalRendererCount = allSceneRenderers != null ? allSceneRenderers.Length : 0;

            // Stage 0 timing & Humanoid completeness
            var swTotal = Stopwatch.StartNew();
            var sw0 = Stopwatch.StartNew();
            BodyBoneMap boneMap = BodyStudioBoneResolver.Resolve(avatarRoot);
            Dictionary<Transform, Transform> preMaSkinMap = BodyStudioBoneResolver.CapturePreMaSkinBoneMap(avatarRoot, boneMap);
            sw0.Stop();

            report.humanoid = BuildHumanoidDiagnostics(boneMap, anonymizer);
            report.componentCounts = BuildComponentCounts(avatarRoot, allTransforms, preMaSkinMap);

            // Stage 1 timing: bone deformation targets & pre/post world matrices
            var sw1 = Stopwatch.StartNew();
            BodyProtectionSettings rawProt = effectiveDraft.protection ?? BodyProtectionSettings.Default();
            bool toggleSkipsStaticGuards = effectiveDraft.toggle != null
                && effectiveDraft.toggle.enabled
                && BodyStudioMenuIntegrator.IsModularAvatarAvailable;
            var evalProt = new BodyProtectionSettings
            {
                floorProtection = rawProt.floorProtection,
                floorOffsetY = rawProt.floorOffsetY,
                syncViewPosition = rawProt.syncViewPosition,
                viewPositionOffset = rawProt.viewPositionOffset,
                syncPhysBones = rawProt.syncPhysBones,
                compensateBoneProxies = rawProt.compensateBoneProxies,
                handleDirectBoneParentedAccessories = rawProt.handleDirectBoneParentedAccessories,
                syncConstraintsAndContacts = !toggleSkipsStaticGuards && rawProt.syncConstraintsAndContacts,
                syncSpsContactRadius = !toggleSkipsStaticGuards && rawProt.syncSpsContactRadius,
                enableObliqueBoneScale = !toggleSkipsStaticGuards && rawProt.enableObliqueBoneScale,
            };
            BodyStudioBoneResolver.ComputePrePostBoneMatrices(
                avatarRoot,
                boneMap,
                in effectiveDraft.main,
                in effectiveDraft.fine,
                in evalProt,
                out Dictionary<Transform, Matrix4x4> preWorld,
                out Dictionary<Transform, Matrix4x4> postWorld);
            sw1.Stop();

            // Stage 2 timing & ClothFit PCG telemetry
            var sw2 = Stopwatch.StartNew();
            BodyClothingClassification classification = BodyStudioClothingDetector.Detect(
                avatarRoot, effectiveDraft.cloth, estimateClearance: false);

            PopulateRendererDiagnostics(report, avatarRoot, classification, anonymizer);

            bool useRecorded = s_hasRecordedBuildTimings
                && MatchesRecordedAvatar(avatarRoot);

            if (useRecorded)
            {
                sw2.Stop();
                swTotal.Stop();
                PopulateFromRecordedTelemetry(report.pipeline, effectiveDraft.cloth, anonymizer);
            }
            else
            {
                try
                {
                    EvaluateLiveClothFitDiagnostics(
                        classification,
                        effectiveDraft.cloth,
                        preWorld,
                        postWorld,
                        anonymizer,
                        report.pipeline);
                }
                catch (Exception ex)
                {
                    report.diagnosticNotes.Add("LiveClothEvalError: " + anonymizer.ScrubFreeText(SanitizeText(ex.Message)));
                }
                sw2.Stop();
                swTotal.Stop();

                report.pipeline.source = "LiveEditorDryRun";
                report.pipeline.pass0Ms = Math.Round(sw0.Elapsed.TotalMilliseconds, 3);
                report.pipeline.pass1Ms = Math.Round(sw1.Elapsed.TotalMilliseconds, 3);
                report.pipeline.pass2Ms = Math.Round(sw2.Elapsed.TotalMilliseconds, 3);
                report.pipeline.totalMs = Math.Round(swTotal.Elapsed.TotalMilliseconds, 3);
            }

            // Circumference measurements (cm)
            try
            {
                BodyCircumferenceReport circ = BodyStudioCircumference.Measure(avatarRoot, boneMap, effectiveDraft);
                report.circumferences = new BodyStudioCircumferenceSummaryDiag
                {
                    isValid = circ.IsValid,
                    bustCm = circ.Bust.IsValid ? (float)Math.Round(circ.Bust.PerimeterCm, 2) : 0f,
                    underbustCm = circ.Underbust.IsValid ? (float)Math.Round(circ.Underbust.PerimeterCm, 2) : 0f,
                    waistCm = circ.Waist.IsValid ? (float)Math.Round(circ.Waist.PerimeterCm, 2) : 0f,
                    hipCm = circ.Hip.IsValid ? (float)Math.Round(circ.Hip.PerimeterCm, 2) : 0f,
                    thighCm = circ.Thigh.IsValid ? (float)Math.Round(circ.Thigh.PerimeterCm, 2) : 0f,
                };
            }
            catch (Exception ex)
            {
                report.diagnosticNotes.Add("CircumferenceEvalError: " + anonymizer.ScrubFreeText(SanitizeText(ex.Message)));
            }

            // Doctor compatibility warnings
            List<BodyDoctorWarning> doctorWarnings = BodyStudioBoneResolver.RunDoctorChecks(avatarRoot, studio);
            if (doctorWarnings != null)
            {
                for (int i = 0; i < doctorWarnings.Count; i++)
                {
                    BodyDoctorWarning w = doctorWarnings[i];
                    report.doctorIssues.Add(new BodyStudioDoctorIssueDiag
                    {
                        severity = w.Level.ToString(),
                        code = SanitizeText(w.Code ?? ""),
                        contextObject = w.Context != null ? anonymizer.MapUnityObject(w.Context) : "",
                    });
                }
            }

            PopulateSettingsAndPreset(report, studio, effectiveDraft, anonymizer, anonymizeNames);
            return report;
        }

        //------------------------------------------------------------------------------------------
        // Environment & Package Matrix

        private static BodyStudioEnvironmentDiag BuildEnvironmentInfo()
        {
            // Intentionally omits SystemInfo.deviceName (machine hostname) to guarantee privacy.
            return new BodyStudioEnvironmentDiag
            {
                unityVersion = SanitizeText(Application.unityVersion),
                platform = Application.platform.ToString(),
                graphicsDeviceType = SystemInfo.graphicsDeviceType.ToString(),
                graphicsShaderLevel = SystemInfo.graphicsShaderLevel,
                supportsComputeShaders = SystemInfo.supportsComputeShaders,
                activeColorSpace = QualitySettings.activeColorSpace.ToString(),
                isScriptableRenderPipeline = GraphicsSettings.currentRenderPipeline != null,
            };
        }

        private static BodyStudioPackageMatrixDiag BuildPackageMatrix()
        {
            Dictionary<string, string> upmVersions = CollectRegisteredPackageVersions();
            return new BodyStudioPackageMatrixDiag
            {
                unity = SanitizeText(Application.unityVersion),
                ndmf = ResolvePackageVersion(
                    upmVersions,
                    "nadena.dev.ndmf",
                    "nadena.dev.ndmf.BuildContext"),
                modularAvatar = ResolvePackageVersion(
                    upmVersions,
                    "nadena.dev.modular-avatar",
                    "nadena.dev.modular_avatar.core.ModularAvatarMergeArmature"),
                aao = ResolvePackageVersion(
                    upmVersions,
                    "com.anatawa12.avatar-optimizer",
                    "Anatawa12.AvatarOptimizer.TraceAndOptimize"),
                vrcsdk = ResolvePackageVersion(
                    upmVersions,
                    "com.vrchat.avatars",
                    "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor",
                    "com.vrchat.base"),
                lilToon = ResolveLilToonVersion(upmVersions),
                lilMCR = ResolveLilMcrVersion(upmVersions),
            };
        }

        private static Dictionary<string, string> CollectRegisteredPackageVersions()
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                MethodInfo getAll = typeof(PackageInfo).GetMethod(
                    "GetAllRegisteredPackages",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (getAll != null && getAll.Invoke(null, null) is PackageInfo[] infos)
                {
                    for (int i = 0; i < infos.Length; i++)
                    {
                        PackageInfo pi = infos[i];
                        if (pi != null && !string.IsNullOrEmpty(pi.name) && !string.IsNullOrEmpty(pi.version))
                            dict[pi.name] = SanitizeVersionIdentifier(pi.version);
                    }
                }
            }
            catch
            {
                // Fallback to per-assembly lookup and packages-lock.json below.
            }

            if (dict.Count == 0)
            {
                try
                {
                    DirectoryInfo parent = Directory.GetParent(Application.dataPath);
                    if (parent != null)
                    {
                        string lockFile = Path.Combine(parent.FullName, "Packages", "packages-lock.json");
                        if (File.Exists(lockFile))
                        {
                            string txt = File.ReadAllText(lockFile, Encoding.UTF8);
                            ParsePackagesLockVersions(txt, dict);
                        }
                    }
                }
                catch { }
            }
            return dict;
        }

        private static void ParsePackagesLockVersions(string lockJson, Dictionary<string, string> dst)
        {
            if (string.IsNullOrEmpty(lockJson)) return;
            var entryRe = new Regex(
                @"""([a-zA-Z0-9_.\-]+)""\s*:\s*\{[^{}]*""version""\s*:\s*""([^""]+)""",
                RegexOptions.CultureInvariant);
            foreach (Match m in entryRe.Matches(lockJson))
            {
                string pkg = m.Groups[1].Value;
                string ver = SanitizeVersionIdentifier(m.Groups[2].Value);
                if (!string.IsNullOrEmpty(pkg) && !string.IsNullOrEmpty(ver) && !dst.ContainsKey(pkg))
                    dst[pkg] = ver;
            }
        }

        private static string ResolvePackageVersion(
            Dictionary<string, string> upmVersions,
            string primaryPackageId,
            string probeTypeFullName,
            string fallbackPackageId = null)
        {
            if (upmVersions.TryGetValue(primaryPackageId, out string v) && !string.IsNullOrEmpty(v))
                return v;
            if (!string.IsNullOrEmpty(fallbackPackageId) && upmVersions.TryGetValue(fallbackPackageId, out string fv) && !string.IsNullOrEmpty(fv))
                return fv;

            Type probe = BodyStudioBoneResolver.FindType(probeTypeFullName);
            if (probe != null)
            {
                try
                {
                    PackageInfo pi = PackageInfo.FindForAssembly(probe.Assembly);
                    if (pi != null && !string.IsNullOrEmpty(pi.version))
                        return SanitizeVersionIdentifier(pi.version);
                }
                catch { }

                Version asmVer = probe.Assembly.GetName().Version;
                if (asmVer != null)
                    return asmVer.ToString();
                return "installed";
            }

            return "not_installed";
        }

        private static string ResolveLilToonVersion(Dictionary<string, string> upmVersions)
        {
            if (upmVersions.TryGetValue("jp.lilxyzw.liltoon", out string v) && !string.IsNullOrEmpty(v))
                return v;

            Type inspectorType = BodyStudioBoneResolver.FindType("lilToon.lilToonInspector");
            if (inspectorType != null)
            {
                try
                {
                    PackageInfo pi = PackageInfo.FindForAssembly(inspectorType.Assembly);
                    if (pi != null && !string.IsNullOrEmpty(pi.version))
                        return SanitizeVersionIdentifier(pi.version);

                    FieldInfo verField = inspectorType.GetField(
                        "versionFull",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                    if (verField != null && verField.GetValue(null) is string vf && !string.IsNullOrEmpty(vf))
                        return SanitizeVersionIdentifier(vf);
                }
                catch { }

                return "installed";
            }

            return Shader.Find("lilToon") != null ? "installed" : "not_installed";
        }

        private static string ResolveLilMcrVersion(Dictionary<string, string> upmVersions)
        {
            if (upmVersions.TryGetValue("jp.irohauwu.lilmcr", out string upm) && !string.IsNullOrEmpty(upm))
                return upm;

            try
            {
                string pkgAssetJson = Path.Combine(Application.dataPath, "!Macaron_edit", "package.json");
                if (File.Exists(pkgAssetJson))
                {
                    Match m = PackageJsonVersionRegex.Match(File.ReadAllText(pkgAssetJson, Encoding.UTF8));
                    if (m.Success) return SanitizeVersionIdentifier(m.Groups[1].Value);
                }

                DirectoryInfo root = Directory.GetParent(Application.dataPath);
                if (root != null)
                {
                    string readme = Path.Combine(root.FullName, "README.md");
                    if (File.Exists(readme))
                    {
                        Match bm = ReadmeBadgeVersionRegex.Match(File.ReadAllText(readme, Encoding.UTF8));
                        if (bm.Success) return SanitizeVersionIdentifier(bm.Groups[1].Value);
                    }
                }
            }
            catch { }

            return "unknown";
        }

        private static string SanitizeVersionIdentifier(string ver)
        {
            if (string.IsNullOrWhiteSpace(ver)) return "unknown";
            string trimmed = ver.Trim();
            // Strip file:/git+file: URL paths if a local embedded/tarball dependency was recorded in lockfiles.
            if (trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains(":\\")
                || trimmed.Contains(":/")
                || trimmed.StartsWith("/", StringComparison.Ordinal))
            {
                return "local_package";
            }
            return SanitizeText(trimmed);
        }

        //------------------------------------------------------------------------------------------
        // Humanoid Mapping & Component Counts

        private static BodyStudioHumanoidDiag BuildHumanoidDiagnostics(BodyBoneMap map, NameAnonymizer anonymizer)
        {
            var diag = new BodyStudioHumanoidDiag
            {
                isHumanoid = map != null && map.IsHumanoid,
                totalStandardBones = (int)HumanBodyBones.LastBone,
                requiredCoreBoneCount = CoreRequiredHumanBones.Length,
            };

            if (map == null) return diag;

            Animator anim = map.Animator;
            if (map.IsHumanoid && anim != null)
            {
                int mappedCount = 0;
                for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
                {
                    var hbb = (HumanBodyBones)b;
                    Transform tf = anim.GetBoneTransform(hbb);
                    if (tf != null)
                    {
                        mappedCount++;
                        diag.mappedHumanoidBones.Add(hbb.ToString());
                    }
                }
                diag.mappedStandardBoneCount = mappedCount;
                diag.completenessRatio = diag.totalStandardBones > 0
                    ? (float)Math.Round((double)mappedCount / diag.totalStandardBones, 4)
                    : 0f;

                int coreMapped = 0;
                for (int i = 0; i < CoreRequiredHumanBones.Length; i++)
                {
                    HumanBodyBones hb = CoreRequiredHumanBones[i];
                    if (anim.GetBoneTransform(hb) != null)
                        coreMapped++;
                    else
                        diag.missingCoreOrTorsoBones.Add(hb.ToString());
                }
                for (int i = 0; i < OptionalTorsoLimbBones.Length; i++)
                {
                    HumanBodyBones hb = OptionalTorsoLimbBones[i];
                    if (anim.GetBoneTransform(hb) == null)
                        diag.missingCoreOrTorsoBones.Add(hb.ToString());
                }

                diag.mappedCoreBoneCount = coreMapped;
                diag.coreCompletenessRatio = CoreRequiredHumanBones.Length > 0
                    ? (float)Math.Round((double)coreMapped / CoreRequiredHumanBones.Length, 4)
                    : 0f;
            }

            diag.leftBreastBoneCount = map.LeftBreastChain.Count;
            diag.rightBreastBoneCount = map.RightBreastChain.Count;
            diag.leftHipAuxBoneCount = map.LeftHipAuxBones.Count;
            diag.rightHipAuxBoneCount = map.RightHipAuxBones.Count;
            diag.leftFingerBoneCount = map.LeftFingers.Count;
            diag.rightFingerBoneCount = map.RightFingers.Count;

            AppendMappedBoneList(map.LeftBreastChain, anonymizer, diag.detectedAuxiliaryBones);
            AppendMappedBoneList(map.RightBreastChain, anonymizer, diag.detectedAuxiliaryBones);
            AppendMappedBoneList(map.LeftHipAuxBones, anonymizer, diag.detectedAuxiliaryBones);
            AppendMappedBoneList(map.RightHipAuxBones, anonymizer, diag.detectedAuxiliaryBones);

            return diag;
        }

        private static void AppendMappedBoneList(List<Transform> src, NameAnonymizer anonymizer, List<string> dst)
        {
            for (int i = 0; i < src.Count; i++)
            {
                if (src[i] != null)
                    dst.Add(anonymizer.MapBone(src[i]));
            }
        }

        private static BodyStudioComponentCountsDiag BuildComponentCounts(
            GameObject avatarRoot,
            Transform[] allTransforms,
            Dictionary<Transform, Transform> preMaSkinMap)
        {
            var counts = new BodyStudioComponentCountsDiag();
            var mergedUnion = new HashSet<Transform>();

            if (allTransforms != null)
            {
                for (int i = 0; i < allTransforms.Length; i++)
                {
                    Transform t = allTransforms[i];
                    if (t == null || t == avatarRoot.transform) continue;
                    if (IsDollarGuidDuplicateName(t.name))
                    {
                        counts.dollarGuidBoneCount++;
                        mergedUnion.Add(t);
                    }
                }
            }

            if (preMaSkinMap != null)
            {
                counts.preMaMergeDuplicateBoneCount = preMaSkinMap.Count;
                foreach (var kv in preMaSkinMap)
                {
                    if (kv.Key != null) mergedUnion.Add(kv.Key);
                }
            }
            counts.mergedDuplicateBoneCount = mergedUnion.Count;

            Component[] allComps = avatarRoot.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < allComps.Length; i++)
            {
                Component c = allComps[i];
                if (c == null) continue;

                if (c is IConstraint)
                {
                    counts.unityConstraintCount++;
                    continue;
                }

                Type t = c.GetType();
                string tn = t.Name;

                if (tn == "VRCPhysBone")
                    counts.physBoneCount++;
                else if (tn == "VRCPhysBoneCollider")
                    counts.physBoneColliderCount++;
                else if (tn == "VRCContactReceiver")
                    counts.contactReceiverCount++;
                else if (tn == "VRCContactSender")
                    counts.contactSenderCount++;
                else if (VrcConstraintTypeNames.Contains(tn) || HasBaseTypeNamed(t, "VRCConstraintBase"))
                    counts.vrcConstraintCount++;
                else if (tn == "ModularAvatarMergeArmature")
                    counts.maMergeArmatureCount++;
                else if (tn == "ModularAvatarBoneProxy")
                    counts.maBoneProxyCount++;
                else if (tn == "ModularAvatarScaleAdjuster")
                    counts.maScaleAdjusterCount++;
                else if (tn == "ModularAvatarFloorAdjuster")
                    counts.maFloorAdjusterCount++;
            }

            counts.totalContactCount = counts.contactReceiverCount + counts.contactSenderCount;
            counts.totalConstraintCount = counts.unityConstraintCount + counts.vrcConstraintCount;
            return counts;
        }

        private static bool IsDollarGuidDuplicateName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith("$", StringComparison.Ordinal)) return true;
            int idx = name.IndexOf('$');
            return idx > 0 && idx < name.Length - 1;
        }

        private static bool HasBaseTypeNamed(Type t, string baseTypeName)
        {
            for (Type cur = t.BaseType; cur != null; cur = cur.BaseType)
            {
                if (string.Equals(cur.Name, baseTypeName, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        //------------------------------------------------------------------------------------------
        // Renderer Metadata & Live ClothFit PCG Convergence Evaluation

        private static void PopulateRendererDiagnostics(
            BodyStudioDiagnosticReport report,
            GameObject avatarRoot,
            BodyClothingClassification cls,
            NameAnonymizer anonymizer)
        {
            var roleByRenderer = new Dictionary<Renderer, string>();
            for (int i = 0; i < cls.BodyRenderers.Count; i++)
                if (cls.BodyRenderers[i] != null) roleByRenderer[cls.BodyRenderers[i]] = "Body";
            for (int i = 0; i < cls.ClothingTargets.Count; i++)
            {
                BodyClothingTarget ct = cls.ClothingTargets[i];
                if (ct != null && ct.Renderer != null)
                    roleByRenderer[ct.Renderer] = ct.IsExcludedByUser ? "ClothingExcludedByUser" : ("Clothing:" + ct.Reason);
            }
            for (int i = 0; i < cls.ExcludedRenderers.Count; i++)
            {
                Renderer er = cls.ExcludedRenderers[i];
                if (er != null && !roleByRenderer.ContainsKey(er))
                    roleByRenderer[er] = "Excluded";
            }

            List<Renderer> avatarRenderers = MacaronCore.AvatarRenderers(avatarRoot);
            for (int i = 0; i < avatarRenderers.Count; i++)
            {
                Renderer r = avatarRenderers[i];
                if (r == null) continue;
                Mesh m = BodyStudioClothingDetector.GetSharedMesh(r);

                var entry = new BodyStudioRendererDiag
                {
                    rendererName = anonymizer.MapRenderer(r),
                    rendererType = r.GetType().Name,
                    role = roleByRenderer.TryGetValue(r, out string role) ? role : "Other",
                    activeInHierarchy = r.gameObject.activeInHierarchy,
                    enabled = r.enabled,
                    vertexCount = m != null ? m.vertexCount : 0,
                    subMeshCount = m != null ? m.subMeshCount : 0,
                    boneCount = (r is SkinnedMeshRenderer smr && smr.bones != null) ? smr.bones.Length : 0,
                    totalBlendShapeCount = m != null ? m.blendShapeCount : 0,
                };

                Material[] mats = r.sharedMaterials;
                if (mats != null)
                {
                    for (int s = 0; s < mats.Length; s++)
                        entry.materials.Add(mats[s] != null ? anonymizer.MapMaterial(mats[s]) : "null");
                }

                if (r is SkinnedMeshRenderer bsSmr && m != null && m.blendShapeCount > 0)
                {
                    for (int b = 0; b < m.blendShapeCount; b++)
                    {
                        float w = bsSmr.GetBlendShapeWeight(b);
                        if (Mathf.Abs(w) > 1e-3f)
                        {
                            string bsName = anonymizer.MapBlendShape(m.GetBlendShapeName(b));
                            entry.activeBlendShapes.Add(bsName + ":" + w.ToString("0.#", CultureInfo.InvariantCulture));
                        }
                    }
                }

                report.renderers.Add(entry);
            }
        }

        private static void PopulateFromRecordedTelemetry(
            BodyStudioPipelineTelemetryDiag dst,
            BodyClothSettings cloth,
            NameAnonymizer anonymizer)
        {
            dst.source = "BuildRecorded";
            dst.pass0Ms = Math.Round(s_recordedPass0Ms, 3);
            dst.pass1Ms = Math.Round(s_recordedPass1Ms, 3);
            dst.pass2Ms = Math.Round(s_recordedPass2Ms, 3);
            dst.totalMs = Math.Round(s_recordedPass0Ms + s_recordedPass1Ms + s_recordedPass2Ms, 3);
            dst.clothSolverEnabled = cloth != null && cloth.enabled;
            dst.evaluatedLayerCount = s_recordedClothLayers.Count;

            for (int i = 0; i < s_recordedClothLayers.Count; i++)
            {
                BodyStudioClothLayerTelemetryDiag src = s_recordedClothLayers[i];
                var copy = new BodyStudioClothLayerTelemetryDiag
                {
                    rendererName = anonymizer.MapRendererName(src.rendererName),
                    vertexCount = src.vertexCount,
                    weldedVertexCount = src.weldedVertexCount,
                    activeSetIterations = src.activeSetIterations,
                    pcgIterations = src.pcgIterations,
                    initialResidualNorm = src.initialResidualNorm,
                    finalResidualNorm = src.finalResidualNorm,
                    relativeResidual = src.relativeResidual,
                    converged = src.converged,
                    usedFallback = src.usedFallback,
                    maxEdgeStrain = src.maxEdgeStrain,
                    preSolveNegativeClearanceVertexCount = src.preSolveNegativeClearanceVertexCount,
                    negativeClearanceVertexCount = src.negativeClearanceVertexCount,
                };
                dst.clothLayers.Add(copy);
                AccumulateLayerIntoPipeline(dst, copy);
            }
        }

        private static void EvaluateLiveClothFitDiagnostics(
            BodyClothingClassification cls,
            BodyClothSettings cloth,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> postWorld,
            NameAnonymizer anonymizer,
            BodyStudioPipelineTelemetryDiag dst)
        {
            BodyClothSettings settings = cloth ?? BodyClothSettings.Default();
            dst.clothSolverEnabled = settings.enabled;
            if (!settings.enabled || cls.BodyRenderers.Count == 0 || cls.ClothingTargets.Count == 0)
                return;

            var activeTargets = new List<BodyClothingTarget>(cls.ClothingTargets.Count);
            for (int i = 0; i < cls.ClothingTargets.Count; i++)
            {
                BodyClothingTarget t = cls.ClothingTargets[i];
                if (t != null && !t.IsExcludedByUser && t.Renderer != null
                    && t.Renderer.enabled && t.Renderer.gameObject.activeInHierarchy)
                {
                    activeTargets.Add(t);
                }
            }
            if (activeTargets.Count == 0) return;

            bool respectShapes = settings.respectActiveBlendShapes;
            BodySurfaceBvh restBodyBvh = BodySurfaceBvh.BuildFromRenderers(cls.BodyRenderers, respectShapes, preWorld);
            BodySurfaceBvh postBodyBvh = BodySurfaceBvh.BuildFromRenderers(cls.BodyRenderers, respectShapes, postWorld);
            if (restBodyBvh.TriangleCount == 0 || postBodyBvh.TriangleCount == 0)
                return;

            var bodyBvhs = new List<BodySurfaceBvh> { postBodyBvh };

            for (int i = 0; i < activeTargets.Count; i++)
            {
                BodyClothingTarget target = activeTargets[i];
                Mesh mesh = BodyStudioClothingDetector.GetSharedMesh(target.Renderer);
                if (mesh == null || mesh.vertexCount == 0) continue;

                BodyStudioClothLayerTelemetryDiag layerDiag = EvaluateSingleClothLayerDryRun(
                    target.Renderer,
                    mesh,
                    restBodyBvh,
                    bodyBvhs,
                    preWorld,
                    postWorld,
                    settings,
                    respectShapes,
                    anonymizer);

                if (layerDiag != null)
                {
                    dst.clothLayers.Add(layerDiag);
                    AccumulateLayerIntoPipeline(dst, layerDiag);
                }
            }

            dst.evaluatedLayerCount = dst.clothLayers.Count;
        }

        private static void AccumulateLayerIntoPipeline(
            BodyStudioPipelineTelemetryDiag dst,
            BodyStudioClothLayerTelemetryDiag layer)
        {
            dst.totalClothVertices += layer.vertexCount;
            dst.totalActiveSetIterations += layer.activeSetIterations;
            dst.totalPcgIterations += layer.pcgIterations;
            if (layer.pcgIterations > dst.maxLayerPcgIterations)
                dst.maxLayerPcgIterations = layer.pcgIterations;
            if (layer.relativeResidual > dst.maxRelativeResidual)
                dst.maxRelativeResidual = layer.relativeResidual;
            if (!layer.converged)
                dst.allLayersConverged = false;
            if (layer.usedFallback)
                dst.anyLayerUsedFallback = true;
            if (layer.maxEdgeStrain > dst.maxEdgeStrain)
                dst.maxEdgeStrain = layer.maxEdgeStrain;
            dst.preSolveNegativeClearanceVertexCount += layer.preSolveNegativeClearanceVertexCount;
            dst.negativeClearanceVertexCount += layer.negativeClearanceVertexCount;
        }

        private static BodyStudioClothLayerTelemetryDiag EvaluateSingleClothLayerDryRun(
            Renderer renderer,
            Mesh mesh,
            BodySurfaceBvh restBodyBvh,
            IReadOnlyList<BodySurfaceBvh> postBodyBvhs,
            Dictionary<Transform, Matrix4x4> preWorld,
            Dictionary<Transform, Matrix4x4> postWorld,
            BodyClothSettings settings,
            bool respectShapes,
            NameAnonymizer anonymizer)
        {
            BodyStudioMeshEval.ReadRestMeshWithBlendShapes(
                renderer, mesh, respectShapes, out Vector3[] restPos, out Vector3[] restNrm);
            int vc = restPos.Length;
            if (vc == 0) return null;

            var restWorldPos = new Vector3[vc];
            var preBlended = new Matrix4x4[vc];
            Matrix4x4[] preSkins = BodyStudioMeshEval.BuildSkinningMatrices(renderer, mesh, preWorld);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(renderer.transform, preWorld, out Matrix4x4 fbPre);
            if (preSkins != null)
                BodyStudioMeshEval.EvaluateSkinned(restPos, restNrm, mesh, preSkins, fbPre, restWorldPos, null, preBlended);
            else
            {
                for (int v = 0; v < vc; v++)
                {
                    preBlended[v] = fbPre;
                    restWorldPos[v] = fbPre.MultiplyPoint3x4(restPos[v]);
                }
            }

            var postWorldPos = new Vector3[vc];
            var postBlended = new Matrix4x4[vc];
            Matrix4x4[] postSkins = BodyStudioMeshEval.BuildSkinningMatrices(renderer, mesh, postWorld);
            BodyStudioMeshEval.ResolveBoneWorldMatrix(renderer.transform, postWorld, out Matrix4x4 fbPost);
            if (postSkins != null)
                BodyStudioMeshEval.EvaluateSkinned(restPos, restNrm, mesh, postSkins, fbPost, postWorldPos, null, postBlended);
            else
            {
                for (int v = 0; v < vc; v++)
                {
                    postBlended[v] = fbPost;
                    postWorldPos[v] = fbPost.MultiplyPoint3x4(restPos[v]);
                }
            }

            float epsMin = settings.epsilonMin;
            float dCap = settings.dCap;
            float cutoff = Mathf.Max(0.12f, dCap * 3.0f);
            float cutoffSq = cutoff * cutoff;
            float openHoleFallback = Mathf.Max(1e-4f, epsMin);

            var origClearance = new float[vc];
            QueryClearances(restWorldPos, restBodyBvh, cutoffSq, openHoleFallback, origClearance);

            BodyClothGraph graph = BodyClothGraph.Build(renderer, mesh, restPos, settings);
            int wc = graph.WeldCount;

            var weldOrigDist = new float[wc];
            var weldPostPos = new Vector3[wc];
            for (int w = 0; w < wc; w++)
            {
                int[] members = graph.WeldToVerts[w];
                float minD = origClearance[members[0]];
                for (int m = 1; m < members.Length; m++)
                {
                    if (origClearance[members[m]] < minD)
                        minD = origClearance[members[m]];
                }
                weldOrigDist[w] = minD;
                weldPostPos[w] = postWorldPos[members[0]];
            }

            var weldNewDist = new float[wc];
            var weldNormal = new Vector3[wc];
            var signedGap = new float[wc];
            int preNegVertCount = 0;
            int violations = 0;
            var stack = new int[64];

            for (int w = 0; w < wc; w++)
            {
                float dOrig = weldOrigDist[w];
                if (dOrig <= 0f)
                {
                    weldNewDist[w] = 1f;
                    weldNormal[w] = Vector3.up;
                    continue;
                }
                bool hit = BodySurfaceBvh.QueryMultiBvh(
                    postBodyBvhs, weldPostPos[w], cutoffSq, out float dNew, out Vector3 nOut, out _, stack);
                if (!hit)
                {
                    weldNewDist[w] = 1f;
                    weldNormal[w] = Vector3.up;
                    continue;
                }
                weldNewDist[w] = dNew;
                weldNormal[w] = nOut;
                if (dNew < 0f)
                    preNegVertCount += graph.WeldToVerts[w].Length;

                int rep = graph.WeldToVerts[w][0];
                float nScale = ComputeNormalShrinkScale(in preBlended[rep], in postBlended[rep], nOut);
                float effEps = epsMin * nScale;
                float effCap = dCap * nScale;
                float dTarget = Mathf.Max(effEps, Mathf.Min(dOrig * nScale, effCap));
                float gap = dTarget - dNew;
                float maxFalseInsideDepth = Mathf.Max(0.055f * nScale, effCap * 2.2f);
                float distantRestThresh = Mathf.Max(0.08f, dCap * 3.0f);
                if (dNew < -maxFalseInsideDepth || gap > Mathf.Max(0.08f * nScale, effCap * 3.0f)
                    || (dOrig > distantRestThresh && dNew < -0.025f * nScale))
                {
                    gap = 0f;
                }
                signedGap[w] = gap;
                if (gap > 1e-6f) violations++;
            }

            var diag = new BodyStudioClothLayerTelemetryDiag
            {
                rendererName = anonymizer.MapRenderer(renderer),
                vertexCount = vc,
                weldedVertexCount = wc,
                converged = true,
                maxEdgeStrain = 1f,
                preSolveNegativeClearanceVertexCount = preNegVertCount,
            };

            if (violations == 0)
            {
                diag.negativeClearanceVertexCount = 0;
                return diag;
            }

            // Dry-run Active-Set Jacobi/Sherman-Morrison PCG to measure exact convergence iterations & residual.
            var rowEdgeSum = new float[wc];
            for (int w = 0; w < wc; w++)
            {
                int start = graph.AdjOffsets[w];
                int end = graph.AdjOffsets[w + 1];
                float s = 0f;
                for (int e = start; e < end; e++) s += graph.AdjEdgeWeights[e];
                rowEdgeSum[w] = s;
            }

            float wLap = Mathf.Max(0.01f, settings.laplacianStiffness);
            float wAnchor = 0.005f * wLap;
            float wContact = Mathf.Max(0.5f, settings.contactWeight) * 20f;

            var alphaDiag = new float[wc];
            for (int w = 0; w < wc; w++)
                alphaDiag[w] = wAnchor + wLap * rowEdgeSum[w];

            var u = new Vector3[wc];
            var active = new bool[wc];
            var b = new Vector3[wc];
            var r = new Vector3[wc];
            var z = new Vector3[wc];
            var p = new Vector3[wc];
            var q = new Vector3[wc];

            const int maxOuter = 4;
            const int maxPcg = 50;
            const float relTol = 5e-4f;

            int totalPcgIters = 0;
            int outerUsed = 0;
            float firstInitNorm = 0f;
            float lastFinalNorm = 0f;
            float lastRelRes = 0f;
            bool pcgFailed = false;

            for (int outer = 0; outer < maxOuter; outer++)
            {
                bool changed = false;
                for (int w = 0; w < wc; w++)
                {
                    bool nextAct = false;
                    if (weldOrigDist[w] > 0f)
                    {
                        float gap = signedGap[w];
                        nextAct = outer == 0 ? (gap > 1e-6f) : (Vector3.Dot(u[w], weldNormal[w]) < gap - 1e-5f);
                    }
                    if (nextAct != active[w])
                    {
                        active[w] = nextAct;
                        changed = true;
                    }
                    b[w] = nextAct ? weldNormal[w] * (wContact * signedGap[w]) : Vector3.zero;
                }

                if (outer > 0 && !changed) break;
                outerUsed++;

                double bb = 0.0;
                double rz = 0.0;
                double rrInit = 0.0;
                for (int w = 0; w < wc; w++)
                {
                    Vector3 hu = EvalPcgRow(graph, wLap, wContact, alphaDiag, active, weldNormal, u, w);
                    Vector3 rw = b[w] - hu;
                    r[w] = rw;
                    Vector3 zw = ApplyPrecond(alphaDiag[w], wContact, active[w], weldNormal[w], rw);
                    z[w] = zw;
                    p[w] = zw;
                    bb += Vector3.Dot(b[w], b[w]);
                    rrInit += Vector3.Dot(rw, rw);
                    rz += Vector3.Dot(rw, zw);
                }

                if (outer == 0)
                    firstInitNorm = (float)Math.Sqrt(Math.Max(0.0, rrInit));

                if (bb <= 1e-18 || rz <= 1e-20)
                {
                    lastFinalNorm = 0f;
                    lastRelRes = 0f;
                    continue;
                }
                if (double.IsNaN(rz) || double.IsInfinity(rz) || rz < 0.0)
                {
                    pcgFailed = true;
                    break;
                }

                double initRz = rz;
                double rrCur = rrInit;
                for (int it = 0; it < maxPcg; it++)
                {
                    totalPcgIters++;
                    double pq = 0.0;
                    for (int w = 0; w < wc; w++)
                    {
                        Vector3 qv = EvalPcgRow(graph, wLap, wContact, alphaDiag, active, weldNormal, p, w);
                        q[w] = qv;
                        pq += Vector3.Dot(p[w], qv);
                    }
                    if (double.IsNaN(pq) || double.IsInfinity(pq)) { pcgFailed = true; break; }
                    if (pq <= 1e-20) break;

                    float alpha = (float)(rz / pq);
                    if (float.IsNaN(alpha) || float.IsInfinity(alpha)) { pcgFailed = true; break; }

                    double rzNext = 0.0;
                    rrCur = 0.0;
                    for (int w = 0; w < wc; w++)
                    {
                        u[w] += alpha * p[w];
                        Vector3 rw = r[w] - alpha * q[w];
                        r[w] = rw;
                        Vector3 zw = ApplyPrecond(alphaDiag[w], wContact, active[w], weldNormal[w], rw);
                        z[w] = zw;
                        rrCur += Vector3.Dot(rw, rw);
                        rzNext += Vector3.Dot(rw, zw);
                    }

                    if (double.IsNaN(rzNext) || double.IsInfinity(rzNext) || rzNext < 0.0) { pcgFailed = true; break; }
                    if (rrCur <= (relTol * relTol) * bb || rzNext <= 1e-12 * initRz) break;

                    float beta = (float)(rzNext / rz);
                    rz = rzNext;
                    for (int w = 0; w < wc; w++)
                        p[w] = z[w] + beta * p[w];
                }

                lastFinalNorm = (float)Math.Sqrt(Math.Max(0.0, rrCur));
                lastRelRes = bb > 1e-18 ? (float)Math.Sqrt(Math.Max(0.0, rrCur / bb)) : 0f;
                if (pcgFailed) break;
            }

            if (pcgFailed)
            {
                diag.converged = false;
                diag.usedFallback = true;
                for (int w = 0; w < wc; w++)
                {
                    u[w] = (weldOrigDist[w] > 0f && signedGap[w] > 0f)
                        ? weldNormal[w] * Mathf.Min(signedGap[w], 0.10f)
                        : Vector3.zero;
                }
            }
            else
            {
                for (int w = 0; w < wc; w++)
                {
                    if (weldOrigDist[w] <= 0f || graph.IsWeldRigid[w] || signedGap[w] <= 0f) continue;
                    float proj = Vector3.Dot(u[w], weldNormal[w]);
                    if (proj < signedGap[w])
                        u[w] += weldNormal[w] * (signedGap[w] - proj);
                }
            }

            // Compute post-solve maxEdgeStrain & residual negativeClearanceVertexCount
            float maxStrain = 1f;
            float maxAllowedSetting = Mathf.Max(1.05f, settings.maxEdgeStrain);
            for (int a = 0; a < wc; a++)
            {
                int start = graph.AdjOffsets[a];
                int end = graph.AdjOffsets[a + 1];
                Vector3 pa = weldPostPos[a];
                Vector3 xa = pa + u[a];
                for (int e = start; e < end; e++)
                {
                    int nb = graph.AdjNeighbors[e];
                    if (nb <= a) continue;
                    float restLen = Vector3.Distance(pa, weldPostPos[nb]);
                    if (restLen < 1e-5f) continue;
                    float defLen = Vector3.Distance(xa, weldPostPos[nb] + u[nb]);
                    float ratio = Mathf.Min(defLen / restLen, maxAllowedSetting);
                    if (ratio > maxStrain) maxStrain = ratio;
                }
            }

            int postNegVerts = 0;
            for (int w = 0; w < wc; w++)
            {
                if (weldOrigDist[w] <= 0f) continue;
                Vector3 solvedP = weldPostPos[w] + u[w];
                if (BodySurfaceBvh.QueryMultiBvh(postBodyBvhs, solvedP, cutoffSq, out float dSolved, out _, out _, stack))
                {
                    if (dSolved < -1e-5f)
                        postNegVerts += graph.WeldToVerts[w].Length;
                }
            }

            diag.activeSetIterations = outerUsed;
            diag.pcgIterations = totalPcgIters;
            diag.initialResidualNorm = (float)Math.Round(firstInitNorm, 6);
            diag.finalResidualNorm = (float)Math.Round(lastFinalNorm, 6);
            diag.relativeResidual = (float)Math.Round(lastRelRes, 6);
            diag.maxEdgeStrain = (float)Math.Round(maxStrain, 4);
            diag.negativeClearanceVertexCount = postNegVerts;
            return diag;
        }

        private static void QueryClearances(
            Vector3[] worldPos,
            BodySurfaceBvh bvh,
            float cutoffSq,
            float fallback,
            float[] dst)
        {
            int vc = worldPos.Length;
            Vector3 rMin = bvh.RootMin;
            Vector3 rMax = bvh.RootMax;

            if (vc < 1024)
            {
                var stack = new int[64];
                for (int v = 0; v < vc; v++)
                {
                    Vector3 p = worldPos[v];
                    if (BodySurfaceBvh.AabbDistSq(p, rMin, rMax) > cutoffSq)
                    {
                        dst[v] = fallback;
                        continue;
                    }
                    dst[v] = bvh.QueryClosest(p, cutoffSq, out float d, out _, out _, stack) ? d : fallback;
                }
            }
            else
            {
                var part = Partitioner.Create(0, vc, Math.Max(512, vc / (Environment.ProcessorCount * 2)));
                Parallel.ForEach(part, range =>
                {
                    var stack = new int[64];
                    for (int v = range.Item1; v < range.Item2; v++)
                    {
                        Vector3 p = worldPos[v];
                        if (BodySurfaceBvh.AabbDistSq(p, rMin, rMax) > cutoffSq)
                        {
                            dst[v] = fallback;
                            continue;
                        }
                        dst[v] = bvh.QueryClosest(p, cutoffSq, out float d, out _, out _, stack) ? d : fallback;
                    }
                });
            }
        }

        private static float ComputeNormalShrinkScale(in Matrix4x4 mPre, in Matrix4x4 mPost, Vector3 worldNormal)
        {
            Vector3 c0 = new Vector3(mPre.m00, mPre.m10, mPre.m20);
            Vector3 c1 = new Vector3(mPre.m01, mPre.m11, mPre.m21);
            Vector3 c2 = new Vector3(mPre.m02, mPre.m12, mPre.m22);
            Vector3 r0 = Vector3.Cross(c1, c2);
            Vector3 r1 = Vector3.Cross(c2, c0);
            Vector3 r2 = Vector3.Cross(c0, c1);
            float det = Vector3.Dot(c0, r0);
            Vector3 vLocal = Mathf.Abs(det) >= 1e-10f
                ? new Vector3(Vector3.Dot(r0, worldNormal), Vector3.Dot(r1, worldNormal), Vector3.Dot(r2, worldNormal)) * (1f / det)
                : worldNormal;

            Vector3 qc0 = new Vector3(mPost.m00, mPost.m10, mPost.m20);
            Vector3 qc1 = new Vector3(mPost.m01, mPost.m11, mPost.m21);
            Vector3 qc2 = new Vector3(mPost.m02, mPost.m12, mPost.m22);
            Vector3 vPost = qc0 * vLocal.x + qc1 * vLocal.y + qc2 * vLocal.z;
            return Mathf.Clamp(vPost.magnitude, 0.15f, 1f);
        }

        private static Vector3 EvalPcgRow(
            BodyClothGraph graph,
            float wLap,
            float wContact,
            float[] alphaDiag,
            bool[] active,
            Vector3[] weldNormal,
            Vector3[] vec,
            int w)
        {
            Vector3 val = vec[w] * alphaDiag[w];
            int start = graph.AdjOffsets[w];
            int end = graph.AdjOffsets[w + 1];
            for (int e = start; e < end; e++)
                val -= vec[graph.AdjNeighbors[e]] * (wLap * graph.AdjEdgeWeights[e]);
            if (active[w])
            {
                Vector3 n = weldNormal[w];
                val += n * (wContact * Vector3.Dot(n, vec[w]));
            }
            return val;
        }

        private static Vector3 ApplyPrecond(float alpha, float wContact, bool isActive, Vector3 n, Vector3 r)
        {
            float invAlpha = 1f / Mathf.Max(1e-8f, alpha);
            if (!isActive) return r * invAlpha;
            float factor = wContact / (alpha + wContact);
            return (r - n * (factor * Vector3.Dot(n, r))) * invAlpha;
        }

        //------------------------------------------------------------------------------------------
        // Settings & Cloned Preset Serialization (Anonymized + Sanitized)

        private static void PopulateSettingsAndPreset(
            BodyStudioDiagnosticReport report,
            MacaronBodyStudio studio,
            BodyStudioDraft draft,
            NameAnonymizer anonymizer,
            bool anonymizeNames)
        {
            BodyClothSettings cloth = draft.cloth ?? BodyClothSettings.Default();
            BodyProtectionSettings prot = draft.protection ?? BodyProtectionSettings.Default();
            BodyToggleSettings toggle = draft.toggle ?? BodyToggleSettings.Default();

            var s = new BodyStudioSettingsSummaryDiag
            {
                hasAttachedComponent = studio != null,
                clothEnabled = cloth.enabled,
                epsilonMin = cloth.epsilonMin,
                dCap = cloth.dCap,
                laplacianStiffness = cloth.laplacianStiffness,
                contactWeight = cloth.contactWeight,
                creaseMinDeg = cloth.creaseMinDeg,
                creaseMaxDeg = cloth.creaseMaxDeg,
                maxEdgeStrain = cloth.maxEdgeStrain,
                multiLayerOrdering = cloth.multiLayerOrdering,
                autoDetectRigidIslands = cloth.autoDetectRigidIslands,
                respectActiveBlendShapes = cloth.respectActiveBlendShapes,
                excludedRendererCount = cloth.excludedRenderers != null ? cloth.excludedRenderers.Count : 0,
                bodyReferenceOverrideCount = cloth.bodyReferenceRenderers != null ? cloth.bodyReferenceRenderers.Count : 0,
                rigidSubMeshLockCount = cloth.rigidSubMeshLocks != null ? cloth.rigidSubMeshLocks.Count : 0,
                protection = new BodyProtectionSettings
                {
                    floorProtection = prot.floorProtection,
                    floorOffsetY = prot.floorOffsetY,
                    syncViewPosition = prot.syncViewPosition,
                    viewPositionOffset = prot.viewPositionOffset,
                    syncPhysBones = prot.syncPhysBones,
                    compensateBoneProxies = prot.compensateBoneProxies,
                    handleDirectBoneParentedAccessories = prot.handleDirectBoneParentedAccessories,
                    syncConstraintsAndContacts = prot.syncConstraintsAndContacts,
                    syncSpsContactRadius = prot.syncSpsContactRadius,
                    enableObliqueBoneScale = prot.enableObliqueBoneScale,
                },
                toggleEnabled = toggle.enabled,
                toggleMode = toggle.mode.ToString(),
                toggleSaved = toggle.saved,
                toggleDefaultToCustom = toggle.defaultToCustom,
                toggleDefaultPresetIndex = toggle.defaultPresetIndex,
            };

            if (anonymizeNames)
            {
                s.toggleParameterPrefix = string.Equals(toggle.parameterPrefix, MacaronBodyStudio.ParameterPrefix, StringComparison.Ordinal)
                    ? MacaronBodyStudio.ParameterPrefix
                    : anonymizer.MapCustomLabel(toggle.parameterPrefix, "Param");
                s.toggleMenuDisplayName = string.Equals(toggle.menuDisplayName, "Body Studio", StringComparison.Ordinal)
                    ? "Body Studio"
                    : anonymizer.MapCustomLabel(toggle.menuDisplayName, "Menu");
                if (toggle.presets != null)
                {
                    for (int i = 0; i < toggle.presets.Count; i++)
                        s.togglePresetNames.Add(string.Format(CultureInfo.InvariantCulture, "TogglePreset_{0:00}", i + 1));
                }
            }
            else
            {
                s.toggleParameterPrefix = SanitizeText(toggle.parameterPrefix ?? "");
                s.toggleMenuDisplayName = SanitizeText(toggle.menuDisplayName ?? "");
                if (toggle.presets != null)
                {
                    for (int i = 0; i < toggle.presets.Count; i++)
                        s.togglePresetNames.Add(SanitizeText(toggle.presets[i] != null ? toggle.presets[i].name : ""));
                }
            }
            report.settings = s;

            // Export cloned BodyStudioPresetData (with custom names scrubbed when anonymizeNames is ON).
            string mappedPresetLabel = anonymizeNames
                ? (string.IsNullOrWhiteSpace(draft.activePresetName) ? "Default" : anonymizer.MapCustomLabel(draft.activePresetName, "Preset"))
                : SanitizeText(string.IsNullOrWhiteSpace(draft.activePresetName) ? "Custom" : draft.activePresetName);
            string mappedPresetId = anonymizeNames
                ? (string.IsNullOrWhiteSpace(draft.activePresetName) ? "" : mappedPresetLabel.ToLowerInvariant())
                : SanitizeText(draft.activePresetName ?? "");

            var presetClone = new BodyStudioPresetData
            {
                version = BodyStudioPreset.CurrentFormatVersion,
                id = mappedPresetId,
                name = mappedPresetLabel,
                description = "",
                savedAtUtc = report.exportedAtUtc,
                category = BodyStudioPresetCategory.User,
                targetHeadRatio = 0f,
                main = draft.main,
                fine = draft.fine,
            };
            presetClone.main.Clamp();
            presetClone.fine.Clamp();
            report.preset = presetClone;
        }

        //------------------------------------------------------------------------------------------
        // OS Path / Username / Machine Name Sanitizer & Deterministic Name Anonymizer

        private static void SanitizeReportInPlace(BodyStudioDiagnosticReport report)
        {
            if (report == null) return;
            report.exportedAtUtc = SanitizeText(report.exportedAtUtc);
            report.avatarName = SanitizeText(report.avatarName);

            if (report.environment != null)
            {
                report.environment.unityVersion = SanitizeText(report.environment.unityVersion);
                report.environment.platform = SanitizeText(report.environment.platform);
                report.environment.graphicsDeviceType = SanitizeText(report.environment.graphicsDeviceType);
                report.environment.activeColorSpace = SanitizeText(report.environment.activeColorSpace);
            }

            if (report.packages != null)
            {
                report.packages.unity = SanitizeText(report.packages.unity);
                report.packages.ndmf = SanitizeVersionIdentifier(report.packages.ndmf);
                report.packages.modularAvatar = SanitizeVersionIdentifier(report.packages.modularAvatar);
                report.packages.aao = SanitizeVersionIdentifier(report.packages.aao);
                report.packages.vrcsdk = SanitizeVersionIdentifier(report.packages.vrcsdk);
                report.packages.lilToon = SanitizeVersionIdentifier(report.packages.lilToon);
                report.packages.lilMCR = SanitizeVersionIdentifier(report.packages.lilMCR);
            }

            if (report.humanoid != null)
            {
                SanitizeStringList(report.humanoid.mappedHumanoidBones);
                SanitizeStringList(report.humanoid.missingCoreOrTorsoBones);
                SanitizeStringList(report.humanoid.detectedAuxiliaryBones);
            }

            if (report.pipeline != null)
            {
                report.pipeline.source = SanitizeText(report.pipeline.source);
                if (report.pipeline.clothLayers != null)
                {
                    for (int i = 0; i < report.pipeline.clothLayers.Count; i++)
                    {
                        if (report.pipeline.clothLayers[i] != null)
                            report.pipeline.clothLayers[i].rendererName = SanitizeText(report.pipeline.clothLayers[i].rendererName);
                    }
                }
            }

            if (report.doctorIssues != null)
            {
                for (int i = 0; i < report.doctorIssues.Count; i++)
                {
                    BodyStudioDoctorIssueDiag d = report.doctorIssues[i];
                    if (d == null) continue;
                    d.severity = SanitizeText(d.severity);
                    d.code = SanitizeText(d.code);
                    d.contextObject = SanitizeText(d.contextObject);
                }
            }

            if (report.renderers != null)
            {
                for (int i = 0; i < report.renderers.Count; i++)
                {
                    BodyStudioRendererDiag r = report.renderers[i];
                    if (r == null) continue;
                    r.rendererName = SanitizeText(r.rendererName);
                    r.rendererType = SanitizeText(r.rendererType);
                    r.role = SanitizeText(r.role);
                    SanitizeStringList(r.materials);
                    SanitizeStringList(r.activeBlendShapes);
                }
            }

            if (report.settings != null)
            {
                report.settings.toggleMode = SanitizeText(report.settings.toggleMode);
                report.settings.toggleParameterPrefix = SanitizeText(report.settings.toggleParameterPrefix);
                report.settings.toggleMenuDisplayName = SanitizeText(report.settings.toggleMenuDisplayName);
                SanitizeStringList(report.settings.togglePresetNames);
            }

            if (report.preset != null)
            {
                report.preset.id = SanitizeText(report.preset.id);
                report.preset.name = SanitizeText(report.preset.name);
                report.preset.description = SanitizeText(report.preset.description);
                report.preset.savedAtUtc = SanitizeText(report.preset.savedAtUtc);
            }

            SanitizeStringList(report.diagnosticNotes);
        }

        private static void SanitizeStringList(List<string> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
                list[i] = SanitizeText(list[i]);
        }

        public static string SanitizeText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw ?? "";
            string s = raw;

            // 1. Scrub known Unity & OS directories first (ordered longest path first so <Assets>
            //    matches before <ProjectRoot> and <UserDir>, preserving root markers on paths with spaces).
            List<(string path, string token)> roots = CollectSensitiveRootsLongestFirst();
            for (int i = 0; i < roots.Count; i++)
                s = ReplacePathVariants(s, roots[i].path, roots[i].token);

            // 2. Scrub quoted paths (\"...\", '...', "...") containing spaces, parentheses, or extensionless folders.
            s = JsonEscapedQuotedPathRegex.Replace(s, "\\\"<RedactedPath>\\\"");
            s = SingleQuotedPathRegex.Replace(s, "'<RedactedPath>'");
            s = DoubleQuotedPathRegex.Replace(s, "\"<RedactedPath>\"");

            // 3. Consume any remaining relative subpaths under redacted roots (including spaces)
            //    and any unquoted Windows drive, UNC, or POSIX user/temp paths (including spaces).
            s = RedactedRootSubpathRegex.Replace(s, "<RedactedPath>");
            s = WindowsDrivePathRegex.Replace(s, "<RedactedPath>");
            s = UncPathRegex.Replace(s, "<RedactedUncPath>");
            s = PosixUserPathRegex.Replace(s, "<RedactedPath>");

            // 4. Scrub current OS UserName and MachineName anywhere they remain.
            try
            {
                string user = Environment.UserName;
                if (!string.IsNullOrWhiteSpace(user) && user.Length >= 2
                    && !IsProtectedToken(user))
                {
                    s = ReplaceCaseInsensitive(s, user, "<User>");
                }

                string machine = Environment.MachineName;
                if (!string.IsNullOrWhiteSpace(machine) && machine.Length >= 2
                    && !IsProtectedToken(machine))
                {
                    s = ReplaceCaseInsensitive(s, machine, "<Machine>");
                }
            }
            catch { }

            return s;
        }

        private static List<(string path, string token)> CollectSensitiveRootsLongestFirst()
        {
            var list = new List<(string path, string token)>(16);

            void AddCandidate(string rawPath, string token)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) return;
                string trimmed = rawPath.Trim().TrimEnd('\\', '/');
                if (trimmed.Length < 3) return;
                for (int i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].path, trimmed, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                list.Add((trimmed, token));
            }

            try
            {
                string dataPath = Application.dataPath;
                AddCandidate(dataPath, "<Assets>");
                if (!string.IsNullOrEmpty(dataPath))
                {
                    DirectoryInfo projParent = Directory.GetParent(dataPath);
                    if (projParent != null)
                        AddCandidate(projParent.FullName, "<ProjectRoot>");
                }
            }
            catch { }

            try { AddCandidate(Application.persistentDataPath, "<AppData>"); } catch { }
            try { AddCandidate(Application.temporaryCachePath, "<TempCache>"); } catch { }
            try { AddCandidate(Application.consoleLogPath, "<ConsoleLog>"); } catch { }
            try { AddCandidate(Path.GetTempPath(), "<TempDir>"); } catch { }

            try
            {
                AddCandidate(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "<UserDir>");
                AddCandidate(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "<UserDir>");
                AddCandidate(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "<UserDir>");
                AddCandidate(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "<UserDir>");
                AddCandidate(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "<UserDir>");
                AddCandidate(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "<SystemData>");
            }
            catch { }

            try
            {
                AddCandidate(Environment.GetEnvironmentVariable("OneDrive"), "<UserDir>");
                AddCandidate(Environment.GetEnvironmentVariable("OneDriveConsumer"), "<UserDir>");
                AddCandidate(Environment.GetEnvironmentVariable("OneDriveCommercial"), "<UserDir>");
                AddCandidate(Environment.GetEnvironmentVariable("USERPROFILE"), "<UserDir>");
                AddCandidate(Environment.GetEnvironmentVariable("HOME"), "<UserDir>");
            }
            catch { }

            list.Sort((a, b) => b.path.Length.CompareTo(a.path.Length));
            return list;
        }

        private static bool IsProtectedToken(string candidate)
        {
            string low = candidate.ToLowerInvariant();
            return low == "unity" || low == "user" || low == "admin" || low == "true" || low == "false"
                || low == "null" || low == "main" || low == "hips" || low == "head" || low == "neck"
                || low == "body" || low == "mesh" || low == "json";
        }

        private static string ReplacePathVariants(string text, string rawPath, string token)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || string.IsNullOrEmpty(text)) return text;
            string trimmed = rawPath.TrimEnd('\\', '/');
            if (trimmed.Length < 3) return text;

            string slash = trimmed.Replace('\\', '/');
            string back = trimmed.Replace('/', '\\');
            string jsonEscaped = back.Replace("\\", "\\\\");

            text = ReplaceCaseInsensitive(text, jsonEscaped, token);
            text = ReplaceCaseInsensitive(text, back, token);
            text = ReplaceCaseInsensitive(text, slash, token);
            return text;
        }

        private static string ReplaceCaseInsensitive(string input, string search, string replacement)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(search)) return input;
            int idx = input.IndexOf(search, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return input;

            var sb = new StringBuilder(input.Length);
            int prev = 0;
            while (idx >= 0)
            {
                sb.Append(input, prev, idx - prev);
                sb.Append(replacement);
                prev = idx + search.Length;
                idx = input.IndexOf(search, prev, StringComparison.OrdinalIgnoreCase);
            }
            sb.Append(input, prev, input.Length - prev);
            return sb.ToString();
        }

        private static string GetDefaultExportDirectoryOutsideAssets()
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desktop) && Directory.Exists(desktop))
                    return desktop;

                DirectoryInfo parent = Directory.GetParent(Application.dataPath);
                if (parent != null && Directory.Exists(parent.FullName))
                    return parent.FullName;
            }
            catch { }
            return "";
        }

        private sealed class NameAnonymizer
        {
            private readonly bool _enabled;
            private readonly GameObject _avatarRoot;
            private readonly Dictionary<Transform, string> _humanoidByTransform = new Dictionary<Transform, string>();
            private readonly Dictionary<GameObject, string> _avatarMap = new Dictionary<GameObject, string>();
            private readonly Dictionary<Renderer, string> _rendererMap = new Dictionary<Renderer, string>();
            private readonly Dictionary<Material, string> _matMap = new Dictionary<Material, string>();
            private readonly Dictionary<Transform, string> _auxBoneMap = new Dictionary<Transform, string>();
            private readonly Dictionary<GameObject, string> _objectMap = new Dictionary<GameObject, string>();
            private readonly Dictionary<string, string> _blendShapeMap = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> _customLabelMap = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly List<(string raw, string token)> _freeTextScrubPairs = new List<(string, string)>();

            public NameAnonymizer(
                GameObject avatarRoot,
                BodyStudioDraft draft,
                MacaronBodyStudio studio,
                bool enabled)
            {
                _enabled = enabled;
                _avatarRoot = avatarRoot;
                if (avatarRoot == null) return;

                Animator anim = avatarRoot.GetComponent<Animator>();
                if (anim == null || !anim.isHuman)
                {
                    foreach (Animator a in avatarRoot.GetComponentsInChildren<Animator>(true))
                    {
                        if (a != null && a.isHuman) { anim = a; break; }
                    }
                }

                if (anim != null && anim.isHuman)
                {
                    for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
                    {
                        var hb = (HumanBodyBones)b;
                        Transform tf = anim.GetBoneTransform(hb);
                        if (tf != null && !_humanoidByTransform.ContainsKey(tf))
                            _humanoidByTransform[tf] = hb.ToString();
                    }
                }

                if (!_enabled) return;

                MapAvatar(avatarRoot);
                List<Renderer> rends = MacaronCore.AvatarRenderers(avatarRoot);
                for (int i = 0; i < rends.Count; i++)
                {
                    Renderer r = rends[i];
                    if (r == null) continue;
                    string rToken = MapRenderer(r);
                    RegisterScrub(r.name, rToken);

                    Material[] mats = r.sharedMaterials;
                    if (mats != null)
                    {
                        for (int m = 0; m < mats.Length; m++)
                        {
                            if (mats[m] != null)
                                RegisterScrub(mats[m].name, MapMaterial(mats[m]));
                        }
                    }
                }

                if (draft != null && !string.IsNullOrWhiteSpace(draft.activePresetName))
                    RegisterScrub(draft.activePresetName, MapCustomLabel(draft.activePresetName, "Preset"));
                if (studio != null && !string.IsNullOrWhiteSpace(studio.activePresetName))
                    RegisterScrub(studio.activePresetName, MapCustomLabel(studio.activePresetName, "Preset"));

                Transform[] allTfs = avatarRoot.GetComponentsInChildren<Transform>(true);
                if (allTfs != null)
                {
                    for (int i = 0; i < allTfs.Length; i++)
                    {
                        Transform tf = allTfs[i];
                        if (tf == null || tf == avatarRoot.transform || _humanoidByTransform.ContainsKey(tf))
                            continue;
                        if (tf.GetComponent<Renderer>() != null)
                            continue;
                        RegisterScrub(tf.name, "Object");
                    }
                }

                _freeTextScrubPairs.Sort((a, b) => b.raw.Length.CompareTo(a.raw.Length));
            }

            public string MapAvatar(GameObject go)
            {
                if (go == null) return "None";
                if (!_enabled) return SanitizeText(go.name);
                if (!_avatarMap.TryGetValue(go, out string tok))
                {
                    tok = string.Format(CultureInfo.InvariantCulture, "Avatar_{0:00}", _avatarMap.Count + 1);
                    _avatarMap.Add(go, tok);
                    RegisterScrub(go.name, tok);
                }
                return tok;
            }

            public string MapRenderer(Renderer r)
            {
                if (r == null) return "None";
                if (!_enabled) return SanitizeText(r.name);
                if (!_rendererMap.TryGetValue(r, out string tok))
                {
                    tok = string.Format(CultureInfo.InvariantCulture, "Mesh_{0:00}", _rendererMap.Count + 1);
                    _rendererMap.Add(r, tok);
                }
                return tok;
            }

            /// <summary>For a recorded name without its object: the token this renderer has elsewhere in the report.</summary>
            public string MapRendererName(string raw)
            {
                if (_enabled && _avatarRoot != null)
                {
                    foreach (Renderer r in _avatarRoot.GetComponentsInChildren<Renderer>(true))
                        if (string.Equals(r.name, raw, StringComparison.Ordinal)) return MapRenderer(r);
                }
                return MapCustomLabel(raw, "ClothLayer");
            }

            public string MapMaterial(Material m)
            {
                if (m == null) return "null";
                if (!_enabled) return SanitizeText(m.name);
                if (!_matMap.TryGetValue(m, out string tok))
                {
                    tok = string.Format(CultureInfo.InvariantCulture, "Mat_{0:00}", _matMap.Count + 1);
                    _matMap.Add(m, tok);
                }
                return tok;
            }

            public string MapBlendShape(string rawName)
            {
                if (string.IsNullOrEmpty(rawName)) return "";
                if (!_enabled) return SanitizeText(rawName);
                if (!_blendShapeMap.TryGetValue(rawName, out string tok))
                {
                    tok = string.Format(CultureInfo.InvariantCulture, "BlendShape_{0:00}", _blendShapeMap.Count + 1);
                    _blendShapeMap.Add(rawName, tok);
                }
                return tok;
            }

            public string MapBone(Transform t)
            {
                if (t == null) return "None";
                if (_humanoidByTransform.TryGetValue(t, out string hbName))
                    return hbName;
                if (!_enabled) return SanitizeText(t.name);
                if (!_auxBoneMap.TryGetValue(t, out string tok))
                {
                    tok = string.Format(CultureInfo.InvariantCulture, "AuxBone_{0:00}", _auxBoneMap.Count + 1);
                    _auxBoneMap.Add(t, tok);
                }
                return tok;
            }

            public string MapUnityObject(UnityEngine.Object obj)
            {
                if (obj == null) return "";
                if (!_enabled) return SanitizeText(obj.name);

                if (obj is GameObject go)
                    return MapGameObject(go);
                if (obj is Renderer r)
                    return MapRenderer(r);
                if (obj is Material mat)
                    return MapMaterial(mat);
                if (obj is Transform tf)
                    return MapBone(tf);
                if (obj is Component comp)
                    return MapGameObject(comp.gameObject);

                return MapCustomLabel(obj.name, "Asset");
            }

            public string MapGameObject(GameObject go)
            {
                if (go == null) return "None";
                if (go == _avatarRoot) return MapAvatar(go);
                if (!_enabled) return SanitizeText(go.name);

                Renderer r = go.GetComponent<Renderer>();
                if (r != null) return MapRenderer(r);
                if (_humanoidByTransform.TryGetValue(go.transform, out string hb))
                    return hb;
                if (_auxBoneMap.TryGetValue(go.transform, out string auxTok))
                    return auxTok;

                if (!_objectMap.TryGetValue(go, out string tok))
                {
                    tok = string.Format(CultureInfo.InvariantCulture, "Object_{0:00}", _objectMap.Count + 1);
                    _objectMap.Add(go, tok);
                }
                return tok;
            }

            public string MapCustomLabel(string raw, string prefix)
            {
                if (string.IsNullOrWhiteSpace(raw)) return "";
                if (!_enabled) return SanitizeText(raw);
                string key = prefix + ":" + raw;
                if (!_customLabelMap.TryGetValue(key, out string tok))
                {
                    int idx = 1;
                    foreach (var kv in _customLabelMap)
                    {
                        if (kv.Key.StartsWith(prefix + ":", StringComparison.Ordinal))
                            idx++;
                    }
                    tok = string.Format(CultureInfo.InvariantCulture, "{0}_{1:00}", prefix, idx);
                    _customLabelMap.Add(key, tok);
                }
                return tok;
            }

            public string ScrubFreeText(string text)
            {
                if (!_enabled || string.IsNullOrEmpty(text)) return text;
                string s = text;
                for (int i = 0; i < _freeTextScrubPairs.Count; i++)
                {
                    var pair = _freeTextScrubPairs[i];
                    s = ReplaceCaseInsensitive(s, pair.raw, pair.token);
                }
                return s;
            }

            private void RegisterScrub(string raw, string token)
            {
                if (string.IsNullOrWhiteSpace(raw) || raw.Length < 3) return;
                if (Enum.TryParse<HumanBodyBones>(raw, true, out _)) return;
                if (IsProtectedToken(raw)) return;
                for (int i = 0; i < _freeTextScrubPairs.Count; i++)
                {
                    if (string.Equals(_freeTextScrubPairs[i].raw, raw, StringComparison.OrdinalIgnoreCase))
                        return;
                }
                _freeTextScrubPairs.Add((raw, token));
            }
        }
    }
}
