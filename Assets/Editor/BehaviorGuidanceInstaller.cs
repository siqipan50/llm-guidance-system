using BehaviorGuidance;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class BehaviorGuidanceInstaller
{
    private static readonly string[] ExperimentScenePaths =
    {
        "Assets/Scenes/Static_Electric_Field.unity",
        "Assets/Scenes/Static_Magnetic_Field.unity",
        "Assets/Scenes/Wave_Polarization.unity"
    };

    [MenuItem("Tools/Behavior Guidance/Install In Current Scene")]
    public static void InstallInCurrentScene()
    {
        InstallInCurrentSceneInternal(null);
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        Debug.Log("[BehaviorGuidance] Installed. Press Play, then use Ctrl+Shift+P/H/R/I/S/L/T for debug tests or F8 for standby.");
    }

    [MenuItem("Tools/Behavior Guidance/Install Or Sync In All Experiment Scenes")]
    public static void InstallOrSyncInAllExperimentScenes()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[BehaviorGuidance] Stop Play Mode before syncing guidance across scenes.");
            return;
        }

        var template = CaptureInstallTemplateFromOpenScene();
        var originalScenePath = SceneManager.GetActiveScene().path;

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[BehaviorGuidance] Multi-scene sync cancelled.");
            return;
        }

        var syncedScenes = 0;
        var addedProbes = 0;

        foreach (var scenePath in ExperimentScenePaths)
        {
            if (!SceneAssetExists(scenePath))
            {
                Debug.LogWarning("[BehaviorGuidance] Scene not found, skipped: " + scenePath);
                continue;
            }

            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            InstallInCurrentSceneInternal(template);
            var sceneProbeCount = AddProbesToSceneObjectsInternal();
            addedProbes += sceneProbeCount;

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            syncedScenes++;
            Debug.Log("[BehaviorGuidance] Synced " + scene.name + ", added probes: " + sceneProbeCount + ".");
        }

        if (!string.IsNullOrEmpty(originalScenePath) && SceneAssetExists(originalScenePath))
        {
            EditorSceneManager.OpenScene(originalScenePath, OpenSceneMode.Single);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[BehaviorGuidance] Installed/synced guidance in " + syncedScenes + " experiment scenes. Total new probes: " + addedProbes + ".");
    }

    [MenuItem("Tools/Behavior Guidance/Add Probes To Scene Objects")]
    public static void AddProbesToSceneObjects()
    {
        var count = AddProbesToSceneObjectsInternal();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Debug.Log("[BehaviorGuidance] Added probes to " + count + " likely experiment objects.");
    }

    [MenuItem("Tools/Behavior Guidance/Export Portable Unity Package")]
    public static void ExportPortableUnityPackage()
    {
        AssetDatabase.SaveAssets();

        var packageAssets = new[]
        {
            "Assets/Scripts/BehaviorGuidance",
            "Assets/Editor/BehaviorGuidanceInstaller.cs",
            "Assets/StreamingAssets/behavior_task_flow_static_magnetic.json",
            "Assets/StreamingAssets/behavior_task_flow_static_electric.json",
            "Assets/StreamingAssets/behavior_task_flow_wave_polarization.json",
            "Assets/StreamingAssets/behavior_task_flow_template.json"
        };

        var outputPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "BehaviorGuidancePortable.unitypackage"));
        AssetDatabase.ExportPackage(packageAssets, outputPath, ExportPackageOptions.Recurse);
        AssetDatabase.Refresh();
        Debug.Log("[BehaviorGuidance] Portable package exported: " + outputPath);
    }

    [MenuItem("Tools/Behavior Guidance/Open Persistent Log Folder")]
    public static void OpenPersistentLogFolder()
    {
        Directory.CreateDirectory(Application.persistentDataPath);
        EditorUtility.RevealInFinder(Application.persistentDataPath);
        Debug.Log("[BehaviorGuidance] Opened persistent log folder: " + Application.persistentDataPath);
    }

    [MenuItem("Tools/Behavior Guidance/Copy Latest Log Path")]
    public static void CopyLatestLogPath()
    {
        var path = FindLatestPersistentFile("behavior_guidance_*.jsonl");
        if (string.IsNullOrEmpty(path))
        {
            Debug.LogWarning("[BehaviorGuidance] No behavior_guidance_*.jsonl log file found in " + Application.persistentDataPath);
            return;
        }

        EditorGUIUtility.systemCopyBuffer = path;
        Debug.Log("[BehaviorGuidance] Copied latest log path to clipboard: " + path);
    }

    [MenuItem("Tools/Behavior Guidance/Copy Latest Log Tail")]
    public static void CopyLatestLogTail()
    {
        var path = FindLatestPersistentFile("behavior_guidance_*.jsonl");
        if (string.IsNullOrEmpty(path))
        {
            Debug.LogWarning("[BehaviorGuidance] No behavior_guidance_*.jsonl log file found in " + Application.persistentDataPath);
            return;
        }

        var lines = File.ReadAllLines(path);
        var start = Mathf.Max(0, lines.Length - 80);
        var builder = new StringBuilder();
        builder.AppendLine("BehaviorGuidance log tail");
        builder.AppendLine(path);

        for (var i = start; i < lines.Length; i++)
        {
            builder.AppendLine(ToReadableLogLine(lines[i]));
        }

        EditorGUIUtility.systemCopyBuffer = builder.ToString();
        Debug.Log("[BehaviorGuidance] Copied latest log tail to clipboard: " + path);
    }

    [MenuItem("Tools/Behavior Guidance/Copy Latest Metrics JSON")]
    public static void CopyLatestMetricsJson()
    {
        var path = FindLatestPersistentFile("behavior_guidance_metrics_*.json");
        if (string.IsNullOrEmpty(path))
        {
            Debug.LogWarning("[BehaviorGuidance] No behavior_guidance_metrics_*.json file found in " + Application.persistentDataPath);
            return;
        }

        EditorGUIUtility.systemCopyBuffer = File.ReadAllText(path);
        Debug.Log("[BehaviorGuidance] Copied latest metrics JSON to clipboard: " + path);
    }

    private static void InstallInCurrentSceneInternal(GuidanceInstallTemplate template)
    {
        var system = GameObject.Find("GuidanceSystem");
        if (system == null)
        {
            system = new GameObject("GuidanceSystem");
            Undo.RegisterCreatedObjectUndo(system, "Create GuidanceSystem");
        }

        var logger = GetOrAdd<BehaviorGuidanceLogger>(system);
        var metrics = GetOrAdd<BehaviorGuidanceEvaluationMetrics>(system);
        var taskFlow = GetOrAdd<BehaviorGuidanceTaskFlow>(system);
        var rules = GetOrAdd<BehaviorGuidanceRuleEngine>(system);
        var feedback = GetOrAdd<BehaviorGuidanceFeedbackManager>(system);
        var llm = GetOrAdd<BehaviorGuidanceLLMClient>(system);
        var guidance = GetOrAdd<BehaviorGuidanceSystem>(system);
        var status = GetOrAdd<BehaviorGuidanceStatusOverlay>(system);

        logger.writeSessionSummary = true;
        logger.echoEventsAfterCompletion = false;

        metrics.logger = logger;
        metrics.writeEvaluationSummary = true;
        metrics.echoEvaluationSummaryToConsole = true;
        metrics.includeInternalEvents = false;
        metrics.interventionRecoveryWindowSeconds = 60f;

        taskFlow.logger = logger;
        taskFlow.autoSelectConfigByScene = true;
        taskFlow.configFileName = ResolveTaskFlowFileNameForActiveScene();
        taskFlow.loadConfigOnStart = true;

        rules.logger = logger;
        rules.taskFlow = taskFlow;
        rules.config.hesitationThresholdSeconds = 45f;
        rules.config.hesitationActivityGraceSeconds = 12f;
        rules.config.invalidActionCount = 1;

        llm.useMockWhenLLMDisabled = true;
        if (string.IsNullOrEmpty(llm.model)) llm.model = "gpt-4.1-mini";
        if (llm.maxOutputTokens <= 0) llm.maxOutputTokens = 120;
        if (llm.policyMaxOutputTokens <= 0) llm.policyMaxOutputTokens = 900;
        if (llm.maxFeedbackCharacters <= 0 || llm.maxFeedbackCharacters > 160) llm.maxFeedbackCharacters = 160;
        if (string.IsNullOrEmpty(llm.feedbackLanguage)) llm.feedbackLanguage = "English";
        if (string.IsNullOrEmpty(llm.startupPolicyInstruction))
        {
            llm.startupPolicyInstruction = "Use the lab manual as the source of task intent. Use scene metadata and fallback JSON only as observable Unity affordance scaffolds, not as fixed answers. Generate a concise ordered policy for the current scene using only observable objects that are necessary for the manual's task. For relationship events, express the policy as actorObjectName -> targetObjectName.";
        }
        if (string.IsNullOrEmpty(llm.sceneObjectSemantics))
        {
            llm.sceneObjectSemantics = "Object names in this VR lab can be abstract interaction affordances rather than literal physics apparatus. Chargebox/red/blue boxes usually mean a state-setting container: in electrostatics it may assign charge polarity, while in magnetostatics it may assign current direction or energize a current source. Solenoid and Wire are likely field sources/current-carrying objects. Visualization_Cube or visualization area is an observation region for field effects, not a box that physically charges objects.";
        }
        llm.includeGameViewScreenshot = true;
        if (llm.screenshotMaxDimension <= 0) llm.screenshotMaxDimension = 512;
        if (llm.screenshotJpegQuality <= 0) llm.screenshotJpegQuality = 55;
        if (string.IsNullOrEmpty(llm.screenshotDetail)) llm.screenshotDetail = "low";
        llm.includeLabManualContext = true;
        if (llm.maxLabManualCharacters <= 0) llm.maxLabManualCharacters = 6000;
        llm.includeLabManualFileInPolicyGeneration = true;
        if (llm.maxLabManualFileBytes <= 0) llm.maxLabManualFileBytes = 25000000;

        ApplyTemplate(llm, template);

        guidance.logger = logger;
        guidance.taskFlow = taskFlow;
        guidance.ruleEngine = rules;
        guidance.feedbackManager = feedback;
        guidance.llmClient = llm;
        guidance.statusOverlay = status;
        guidance.automaticFeedbackCooldownSeconds = 25f;
        guidance.onDemandFeedbackCooldownSeconds = 2f;
        guidance.skipFeedbackWhileRequestInFlight = true;
        guidance.recentEventsInPrompt = 5;
        guidance.generateTaskPolicyOnStart = true;
        guidance.requireStartupPolicyForMonitoring = true;
        guidance.requireLabManualForPolicyGeneration = false;
        guidance.maxSceneObjectsForPolicyGeneration = 80;
        guidance.writeGeneratedPolicyJson = true;
        guidance.writePolicyGenerationContextJson = true;
        guidance.throttleAutomaticLLMFeedback = true;
        guidance.llmMinimumAutomaticFeedbackCooldownSeconds = 25f;
        guidance.llmMinimumHesitationThresholdSeconds = 40f;
        guidance.pauseMonitoringDuringPolicyGeneration = true;
        guidance.policyActivationGraceSeconds = 1.5f;
        guidance.standbyToggleKey = KeyCode.F8;
        guidance.enableStandbyToggle = true;

        status.guidanceSystem = guidance;
        status.ruleEngine = rules;
        status.taskFlow = taskFlow;

        CreateFeedbackCanvas(feedback, status);
        EnsureEventSystem();

        EditorUtility.SetDirty(system);
        EditorUtility.SetDirty(logger);
        EditorUtility.SetDirty(metrics);
        EditorUtility.SetDirty(taskFlow);
        EditorUtility.SetDirty(rules);
        EditorUtility.SetDirty(feedback);
        EditorUtility.SetDirty(llm);
        EditorUtility.SetDirty(guidance);
        EditorUtility.SetDirty(status);
    }

    private static int AddProbesToSceneObjectsInternal()
    {
        var count = 0;
        foreach (var collider in Object.FindObjectsOfType<Collider>(true))
        {
            var obj = collider.gameObject;
            if (obj.GetComponent<BehaviorGuidanceProbe>() != null)
            {
                continue;
            }

            if (!IsLikelyExperimentObject(obj.name))
            {
                continue;
            }

            Undo.AddComponent<BehaviorGuidanceProbe>(obj);
            EditorUtility.SetDirty(obj);
            count++;
        }

        return count;
    }

    private static GuidanceInstallTemplate CaptureInstallTemplateFromOpenScene()
    {
        var llm = Object.FindObjectOfType<BehaviorGuidanceLLMClient>();
        if (llm == null)
        {
            return null;
        }

        return new GuidanceInstallTemplate
        {
            useLLM = llm.useLLM,
            useMockWhenLLMDisabled = llm.useMockWhenLLMDisabled,
            openAIApiKey = llm.openAIApiKey,
            apiKeyEnvironmentVariable = llm.apiKeyEnvironmentVariable,
            model = llm.model,
            maxOutputTokens = llm.maxOutputTokens,
            policyMaxOutputTokens = llm.policyMaxOutputTokens,
            maxFeedbackCharacters = llm.maxFeedbackCharacters,
            feedbackLanguage = llm.feedbackLanguage,
            includeGameViewScreenshot = llm.includeGameViewScreenshot,
            screenshotMaxDimension = llm.screenshotMaxDimension,
            screenshotJpegQuality = llm.screenshotJpegQuality,
            screenshotDetail = llm.screenshotDetail,
            includeLabManualContext = llm.includeLabManualContext,
            labManualPath = llm.labManualPath,
            labManualText = llm.labManualText,
            startupPolicyInstruction = llm.startupPolicyInstruction,
            sceneObjectSemantics = llm.sceneObjectSemantics,
            maxLabManualCharacters = llm.maxLabManualCharacters,
            includeLabManualFileInPolicyGeneration = llm.includeLabManualFileInPolicyGeneration,
            maxLabManualFileBytes = llm.maxLabManualFileBytes
        };
    }

    private static void ApplyTemplate(BehaviorGuidanceLLMClient llm, GuidanceInstallTemplate template)
    {
        if (template == null)
        {
            return;
        }

        llm.useLLM = template.useLLM;
        llm.useMockWhenLLMDisabled = template.useMockWhenLLMDisabled;
        if (!string.IsNullOrEmpty(template.openAIApiKey)) llm.openAIApiKey = template.openAIApiKey;
        if (!string.IsNullOrEmpty(template.apiKeyEnvironmentVariable)) llm.apiKeyEnvironmentVariable = template.apiKeyEnvironmentVariable;
        if (!string.IsNullOrEmpty(template.model)) llm.model = template.model;
        if (template.maxOutputTokens > 0) llm.maxOutputTokens = template.maxOutputTokens;
        if (template.policyMaxOutputTokens > 0) llm.policyMaxOutputTokens = template.policyMaxOutputTokens;
        if (template.maxFeedbackCharacters > 0) llm.maxFeedbackCharacters = template.maxFeedbackCharacters;
        if (!string.IsNullOrEmpty(template.feedbackLanguage)) llm.feedbackLanguage = template.feedbackLanguage;
        llm.includeGameViewScreenshot = template.includeGameViewScreenshot;
        if (template.screenshotMaxDimension > 0) llm.screenshotMaxDimension = template.screenshotMaxDimension;
        if (template.screenshotJpegQuality > 0) llm.screenshotJpegQuality = template.screenshotJpegQuality;
        if (!string.IsNullOrEmpty(template.screenshotDetail)) llm.screenshotDetail = template.screenshotDetail;
        llm.includeLabManualContext = template.includeLabManualContext;
        if (!string.IsNullOrEmpty(template.labManualPath)) llm.labManualPath = template.labManualPath;
        if (!string.IsNullOrEmpty(template.labManualText)) llm.labManualText = template.labManualText;
        if (!string.IsNullOrEmpty(template.startupPolicyInstruction)) llm.startupPolicyInstruction = template.startupPolicyInstruction;
        if (!string.IsNullOrEmpty(template.sceneObjectSemantics)) llm.sceneObjectSemantics = template.sceneObjectSemantics;
        if (template.maxLabManualCharacters > 0) llm.maxLabManualCharacters = template.maxLabManualCharacters;
        llm.includeLabManualFileInPolicyGeneration = template.includeLabManualFileInPolicyGeneration;
        if (template.maxLabManualFileBytes > 0) llm.maxLabManualFileBytes = template.maxLabManualFileBytes;
    }

    private static string ResolveTaskFlowFileNameForActiveScene()
    {
        var sceneName = SceneManager.GetActiveScene().name.ToLowerInvariant();
        if (sceneName.Contains("electric"))
        {
            return "behavior_task_flow_static_electric.json";
        }

        if (sceneName.Contains("wave") || sceneName.Contains("polar"))
        {
            return "behavior_task_flow_wave_polarization.json";
        }

        if (sceneName.Contains("magnetic"))
        {
            return "behavior_task_flow_static_magnetic.json";
        }

        return "behavior_task_flow_" + sceneName.Replace(" ", "_").Replace("-", "_") + ".json";
    }

    private static bool SceneAssetExists(string scenePath)
    {
        return AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null;
    }

    private static string FindLatestPersistentFile(string pattern)
    {
        var folder = Application.persistentDataPath;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return "";
        }

        var files = Directory.GetFiles(folder, pattern);
        if (files.Length == 0)
        {
            return "";
        }

        var latest = files[0];
        var latestTime = File.GetLastWriteTime(latest);
        for (var i = 1; i < files.Length; i++)
        {
            var time = File.GetLastWriteTime(files[i]);
            if (time > latestTime)
            {
                latest = files[i];
                latestTime = time;
            }
        }

        return latest;
    }

    private static string ToReadableLogLine(string jsonLine)
    {
        if (string.IsNullOrWhiteSpace(jsonLine))
        {
            return "";
        }

        var type = FindJsonStringValue(jsonLine, "type");
        if (type == "EVENT")
        {
            var action = FindJsonStringValue(jsonLine, "actionType");
            var result = FindJsonStringValue(jsonLine, "result");
            var actor = FindJsonStringValue(jsonLine, "actorObjectName");
            if (string.IsNullOrEmpty(actor))
            {
                actor = FindJsonStringValue(jsonLine, "objectName");
            }

            var target = FindJsonStringValue(jsonLine, "targetObjectName");
            var step = FindJsonStringValue(jsonLine, "stepId");
            var detail = FindJsonStringValue(jsonLine, "detail");
            var actorTarget = string.IsNullOrEmpty(target) ? actor : actor + " -> " + target;
            return "EVENT [" + step + "] " + action + " / " + result + " / " + actorTarget + " / " + detail;
        }

        if (type == "TRIGGER")
        {
            var indicator = FindJsonStringValue(jsonLine, "indicator");
            var feedbackType = FindJsonStringValue(jsonLine, "feedbackType");
            var step = FindJsonStringValue(jsonLine, "stepId");
            var observed = FindJsonStringValue(jsonLine, "observedBehavior");
            return "TRIGGER [" + step + "] " + indicator + " / " + feedbackType + " / " + observed;
        }

        if (type == "FEEDBACK")
        {
            var indicator = FindJsonStringValue(jsonLine, "indicator");
            var feedbackType = FindJsonStringValue(jsonLine, "feedbackType");
            var step = FindJsonStringValue(jsonLine, "stepId");
            var source = FindJsonStringValue(jsonLine, "source");
            var message = FindJsonStringValue(jsonLine, "message");
            return "FEEDBACK [" + step + "] " + indicator + " / " + feedbackType + " / source=" + source + " / " + message;
        }

        if (type == "SUMMARY")
        {
            var scene = FindJsonStringValue(jsonLine, "sceneName");
            var step = FindJsonStringValue(jsonLine, "currentStepId");
            return "SUMMARY scene=" + scene + " currentStep=" + step + " / " + jsonLine;
        }

        return jsonLine;
    }

    private static string FindJsonStringValue(string json, string key)
    {
        var marker = "\"" + key + "\":\"";
        var index = json.IndexOf(marker, System.StringComparison.Ordinal);
        if (index < 0)
        {
            return "";
        }

        index += marker.Length;
        var builder = new StringBuilder();
        var escaping = false;
        for (var i = index; i < json.Length; i++)
        {
            var c = json[i];
            if (escaping)
            {
                if (c == 'n') builder.Append(' ');
                else if (c == 'r') builder.Append(' ');
                else if (c == 't') builder.Append(' ');
                else builder.Append(c);
                escaping = false;
                continue;
            }

            if (c == '\\')
            {
                escaping = true;
                continue;
            }

            if (c == '"')
            {
                break;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    private static bool IsLikelyExperimentObject(string name)
    {
        var n = name.ToLowerInvariant();
        return n.Contains("wire")
            || n.Contains("solenoid")
            || n.Contains("charge")
            || n.Contains("sphere")
            || n.Contains("plane")
            || n.Contains("cube")
            || n.Contains("button")
            || n.Contains("polar")
            || n.Contains("linear")
            || n.Contains("quarter")
            || n.Contains("plate")
            || n.Contains("field");
    }

    private static T GetOrAdd<T>(GameObject obj) where T : Component
    {
        var component = obj.GetComponent<T>();
        return component == null ? Undo.AddComponent<T>(obj) : component;
    }

    private static void CreateFeedbackCanvas(BehaviorGuidanceFeedbackManager feedback, BehaviorGuidanceStatusOverlay status)
    {
        var canvas = GameObject.Find("GuidanceFeedbackCanvas");
        if (canvas == null)
        {
            canvas = new GameObject("GuidanceFeedbackCanvas");
            Undo.RegisterCreatedObjectUndo(canvas, "Create GuidanceFeedbackCanvas");
        }

        var canvasComponent = canvas.GetComponent<Canvas>();
        if (canvasComponent == null)
        {
            canvasComponent = canvas.AddComponent<Canvas>();
        }

        canvasComponent.renderMode = RenderMode.ScreenSpaceOverlay;

        var scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null)
        {
            scaler = canvas.AddComponent<CanvasScaler>();
        }

        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        if (canvas.GetComponent<GraphicRaycaster>() == null)
        {
            canvas.AddComponent<GraphicRaycaster>();
        }

        var panel = GameObject.Find("GuidanceFeedbackPanel");
        if (panel == null)
        {
            panel = new GameObject("GuidanceFeedbackPanel");
            Undo.RegisterCreatedObjectUndo(panel, "Create GuidanceFeedbackPanel");
            panel.transform.SetParent(canvas.transform, false);
        }

        if (panel.transform.parent != canvas.transform)
        {
            panel.transform.SetParent(canvas.transform, false);
        }

        var image = panel.GetComponent<Image>();
        if (image == null)
        {
            image = panel.AddComponent<Image>();
        }

        image.color = new Color(0.04f, 0.05f, 0.06f, 0.88f);

        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.16f, 0.72f);
        rect.anchorMax = new Vector2(0.84f, 0.92f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var textObj = GameObject.Find("GuidanceFeedbackText");
        if (textObj == null)
        {
            textObj = new GameObject("GuidanceFeedbackText");
            Undo.RegisterCreatedObjectUndo(textObj, "Create GuidanceFeedbackText");
            textObj.transform.SetParent(panel.transform, false);
        }

        if (textObj.transform.parent != panel.transform)
        {
            textObj.transform.SetParent(panel.transform, false);
        }

        var text = textObj.GetComponent<Text>();
        if (text == null)
        {
            text = textObj.AddComponent<Text>();
        }

        text.text = "Behavior guidance feedback will appear here.";
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 20;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 14;
        text.resizeTextMaxSize = 20;
        text.alignment = TextAnchor.MiddleLeft;
        text.color = Color.white;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;

        var textRect = textObj.GetComponent<RectTransform>();
        textRect.anchorMin = new Vector2(0.04f, 0.12f);
        textRect.anchorMax = new Vector2(0.96f, 0.88f);
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        feedback.feedbackPanel = panel;
        feedback.feedbackText = text;
        feedback.visibleSeconds = 10f;
        panel.SetActive(false);

        CreateStatusOverlay(canvas.transform, status);

        EditorUtility.SetDirty(canvas);
        EditorUtility.SetDirty(panel);
        EditorUtility.SetDirty(textObj);
        EditorUtility.SetDirty(feedback);
        if (status != null)
        {
            EditorUtility.SetDirty(status);
        }
    }

    private static void CreateStatusOverlay(Transform canvasTransform, BehaviorGuidanceStatusOverlay status)
    {
        if (canvasTransform == null || status == null)
        {
            return;
        }

        var panel = GameObject.Find("GuidanceStatusPanel");
        if (panel == null)
        {
            panel = new GameObject("GuidanceStatusPanel");
            Undo.RegisterCreatedObjectUndo(panel, "Create GuidanceStatusPanel");
            panel.transform.SetParent(canvasTransform, false);
        }

        var panelImage = panel.GetComponent<Image>();
        if (panelImage == null)
        {
            panelImage = panel.AddComponent<Image>();
        }

        panelImage.color = new Color(0.035f, 0.04f, 0.05f, 0.82f);
        panelImage.raycastTarget = false;

        var rect = panel.GetComponent<RectTransform>();
        if (rect == null)
        {
            rect = panel.AddComponent<RectTransform>();
        }

        rect.anchorMin = new Vector2(0.66f, 0.935f);
        rect.anchorMax = new Vector2(0.985f, 0.985f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var dotObj = GameObject.Find("GuidanceStatusDot");
        if (dotObj == null)
        {
            dotObj = new GameObject("GuidanceStatusDot");
            Undo.RegisterCreatedObjectUndo(dotObj, "Create GuidanceStatusDot");
            dotObj.transform.SetParent(panel.transform, false);
        }

        var dot = dotObj.GetComponent<Image>();
        if (dot == null)
        {
            dot = dotObj.AddComponent<Image>();
        }

        dot.color = new Color(0.95f, 0.72f, 0.25f, 1f);
        dot.raycastTarget = false;

        var dotRect = dotObj.GetComponent<RectTransform>();
        if (dotRect == null)
        {
            dotRect = dotObj.AddComponent<RectTransform>();
        }

        dotRect.anchorMin = new Vector2(0.045f, 0.34f);
        dotRect.anchorMax = new Vector2(0.095f, 0.66f);
        dotRect.offsetMin = Vector2.zero;
        dotRect.offsetMax = Vector2.zero;

        var textObj = GameObject.Find("GuidanceStatusText");
        if (textObj == null)
        {
            textObj = new GameObject("GuidanceStatusText");
            Undo.RegisterCreatedObjectUndo(textObj, "Create GuidanceStatusText");
            textObj.transform.SetParent(panel.transform, false);
        }

        var text = textObj.GetComponent<Text>();
        if (text == null)
        {
            text = textObj.AddComponent<Text>();
        }

        text.text = "Guidance Preparing  |  Press F8 for standby";
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 14;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 10;
        text.resizeTextMaxSize = 14;
        text.alignment = TextAnchor.MiddleLeft;
        text.color = Color.white;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;

        var textRect = textObj.GetComponent<RectTransform>();
        if (textRect == null)
        {
            textRect = textObj.AddComponent<RectTransform>();
        }

        textRect.anchorMin = new Vector2(0.13f, 0.12f);
        textRect.anchorMax = new Vector2(0.96f, 0.88f);
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        status.statusPanel = panel;
        status.statusDot = dot;
        status.statusText = text;
        status.showToggleHint = true;

        EditorUtility.SetDirty(panel);
        EditorUtility.SetDirty(dotObj);
        EditorUtility.SetDirty(textObj);
    }

    private static void EnsureEventSystem()
    {
        if (Object.FindObjectOfType<EventSystem>() != null)
        {
            return;
        }

        var eventSystem = new GameObject("EventSystem");
        Undo.RegisterCreatedObjectUndo(eventSystem, "Create EventSystem");
        eventSystem.AddComponent<EventSystem>();
        eventSystem.AddComponent<StandaloneInputModule>();
        EditorUtility.SetDirty(eventSystem);
    }

    private class GuidanceInstallTemplate
    {
        public bool useLLM;
        public bool useMockWhenLLMDisabled;
        public string openAIApiKey;
        public string apiKeyEnvironmentVariable;
        public string model;
        public int maxOutputTokens;
        public int policyMaxOutputTokens;
        public int maxFeedbackCharacters;
        public string feedbackLanguage;
        public bool includeGameViewScreenshot;
        public int screenshotMaxDimension;
        public int screenshotJpegQuality;
        public string screenshotDetail;
        public bool includeLabManualContext;
        public string labManualPath;
        public string labManualText;
        public string startupPolicyInstruction;
        public string sceneObjectSemantics;
        public int maxLabManualCharacters;
        public bool includeLabManualFileInPolicyGeneration;
        public int maxLabManualFileBytes;
    }
}
