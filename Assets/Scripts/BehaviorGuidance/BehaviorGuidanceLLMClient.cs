using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceLLMClient : MonoBehaviour
    {
        private const string DefaultStartupPolicyInstruction = "Use the lab manual as the source of task intent. Use scene metadata and fallback JSON only as observable Unity affordance scaffolds, not as fixed answers. Generate a concise ordered policy for the current scene using only observable objects that are necessary for the manual's task. For relationship events, express the policy as actorObjectName -> targetObjectName. Do not force an object into the policy only because it appears in the fallback JSON.";

        public bool useLLM = false;
        public bool useMockWhenLLMDisabled = true;
        public string openAIApiKey = "";
        public string apiKeyEnvironmentVariable = "OPENAI_API_KEY";
        public string model = "gpt-4.1-mini";
        public int maxOutputTokens = 120;
        public int policyMaxOutputTokens = 900;
        public int maxFeedbackCharacters = 160;
        public string feedbackLanguage = "English";
        public bool includeGameViewScreenshot = true;
        public int screenshotMaxDimension = 512;
        public int screenshotJpegQuality = 55;
        public string screenshotDetail = "low";
        public bool includeLabManualContext = true;
        public string labManualPath = "";
        [TextArea(3, 10)]
        public string labManualText = "";
        [TextArea(3, 8)]
        public string startupPolicyInstruction = DefaultStartupPolicyInstruction;
        [TextArea(4, 12)]
        public string sceneObjectSemantics = "Object names in this VR lab can be abstract interaction affordances rather than literal physics apparatus. Chargebox/red/blue boxes usually mean a state-setting container: in electrostatics it may assign charge polarity, while in magnetostatics it may assign current direction or energize/configure a current source. Do not claim that Chargebox literally gives electric charge to a solenoid unless the manual explicitly says so. Solenoid and Wire are likely field sources/current-carrying objects. Visualization_Cube or visualization area is an observation region for field effects, not a box that physically charges objects.";
        public int maxLabManualCharacters = 6000;
        public bool includeLabManualFileInPolicyGeneration = true;
        public int maxLabManualFileBytes = 25000000;
        public bool writeRejectedPolicyDebugJson = true;
        public string rejectedPolicyFilePrefix = "behavior_guidance_policy_rejected_";
        public string lastFeedbackSource = "";

        private bool labManualWarningShown;

        public string ApiKeySourceDescription()
        {
            if (!string.IsNullOrEmpty(openAIApiKey))
            {
                return "Inspector";
            }

            if (!string.IsNullOrEmpty(apiKeyEnvironmentVariable)
                && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(apiKeyEnvironmentVariable)))
            {
                return "environment variable " + apiKeyEnvironmentVariable;
            }

            return "missing";
        }

        public string LabManualSourceDescription()
        {
            if (!includeLabManualContext)
            {
                return "off";
            }

            if (!string.IsNullOrWhiteSpace(labManualText))
            {
                return "Inspector text";
            }

            if (!string.IsNullOrWhiteSpace(labManualPath))
            {
                var resolvedPath = ResolveLabManualPath();
                if (File.Exists(resolvedPath))
                {
                    return "file " + Path.GetFileName(resolvedPath);
                }

                if (Directory.Exists(resolvedPath))
                {
                    var selectedFile = ResolveLabManualFilePathForPolicyGeneration();
                    return File.Exists(selectedFile)
                        ? "folder, auto file " + Path.GetFileName(selectedFile)
                        : "folder";
                }

                return "missing file";
            }

            return "none";
        }

        public IEnumerator GenerateFeedback(GuidanceTrigger trigger, Action<string> onComplete)
        {
            return GenerateFeedback(trigger, "", onComplete);
        }

        public bool HasLabManualContext()
        {
            if (!includeLabManualContext)
            {
                return false;
            }

            if (!string.IsNullOrEmpty(ResolveLabManualText()))
            {
                return true;
            }

            return includeLabManualFileInPolicyGeneration
                && File.Exists(ResolveLabManualFilePathForPolicyGeneration());
        }

        public IEnumerator GenerateTaskFlowPolicy(string sceneMetadata, string fallbackTaskFlowJson, Action<string> onComplete)
        {
            if (!useLLM)
            {
                Debug.Log("[BehaviorGuidance] Startup policy generation skipped because LLM is disabled.");
                onComplete?.Invoke("");
                yield break;
            }

            var apiKey = ResolveApiKey();
            if (string.IsNullOrEmpty(apiKey))
            {
                Debug.LogWarning("[BehaviorGuidance] Startup policy generation skipped because OpenAI API key is missing.");
                onComplete?.Invoke("");
                yield break;
            }

            var input = BuildPolicyPrompt(sceneMetadata, fallbackTaskFlowJson);
            var manualFileDataUrl = "";
            var manualFileName = "";

            if (includeLabManualFileInPolicyGeneration)
            {
                var manualFilePath = ResolveLabManualFilePathForPolicyGeneration();
                manualFileDataUrl = BuildPolicyManualFileDataUrl(manualFilePath);
                manualFileName = string.IsNullOrEmpty(manualFilePath) ? "" : Path.GetFileName(manualFilePath);
                if (!string.IsNullOrEmpty(manualFileDataUrl))
                {
                    Debug.Log("[BehaviorGuidance] Attached lab manual file to startup policy request: " + manualFileName);
                }
            }

            var payload = BuildRequestPayload(input, "", Mathf.Clamp(policyMaxOutputTokens, 300, 4000), manualFileDataUrl, manualFileName);

            using (var request = CreateRequest(payload, apiKey))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning("[BehaviorGuidance] Startup policy generation failed: "
                        + request.error + " / " + request.downloadHandler.text);
                    onComplete?.Invoke("");
                    yield break;
                }

                var message = ExtractResponseText(request.downloadHandler.text);
                var policyJson = NormalizeTaskPolicyJson(ExtractJsonObject(message));
                if (string.IsNullOrEmpty(policyJson))
                {
                    Debug.LogWarning("[BehaviorGuidance] Startup policy generation returned no JSON object.");
                    onComplete?.Invoke("");
                    yield break;
                }

                var repairReason = "";
                if (PolicyNeedsRepair(policyJson, fallbackTaskFlowJson, sceneMetadata, out repairReason))
                {
                    Debug.LogWarning("[BehaviorGuidance] Startup policy JSON needs repair: " + repairReason);
                    WriteRejectedPolicyDebugJson("initial_rejected", policyJson, repairReason);
                    var repairInput = BuildPolicyRepairPrompt(sceneMetadata, fallbackTaskFlowJson, policyJson, repairReason);
                    var repairPayload = BuildRequestPayload(repairInput, "", Mathf.Clamp(policyMaxOutputTokens, 300, 4000), manualFileDataUrl, manualFileName);

                    using (var repairRequest = CreateRequest(repairPayload, apiKey))
                    {
                        yield return repairRequest.SendWebRequest();

                        if (repairRequest.result != UnityWebRequest.Result.Success)
                        {
                            Debug.LogWarning("[BehaviorGuidance] Startup policy repair failed: "
                                + repairRequest.error + " / " + repairRequest.downloadHandler.text);
                            onComplete?.Invoke("");
                            yield break;
                        }

                        var repairMessage = ExtractResponseText(repairRequest.downloadHandler.text);
                        var repairedJson = NormalizeTaskPolicyJson(ExtractJsonObject(repairMessage));
                        var repairedReason = "";
                        if (string.IsNullOrEmpty(repairedJson)
                            || PolicyNeedsRepair(repairedJson, fallbackTaskFlowJson, sceneMetadata, out repairedReason))
                        {
                            Debug.LogWarning("[BehaviorGuidance] Startup policy repair did not produce a usable JSON object: " + repairedReason);
                            WriteRejectedPolicyDebugJson("repair_rejected", repairedJson, repairedReason);
                            onComplete?.Invoke("");
                            yield break;
                        }

                        policyJson = repairedJson;
                        Debug.Log("[BehaviorGuidance] Startup policy JSON repaired by " + model + ".");
                    }
                }

                Debug.Log("[BehaviorGuidance] Startup policy JSON received from " + model + ".");
                onComplete?.Invoke(policyJson);
            }
        }

        public IEnumerator GenerateFeedback(GuidanceTrigger trigger, string taskContext, Action<string> onComplete)
        {
            if (!useLLM)
            {
                if (useMockWhenLLMDisabled)
                {
                    Debug.Log("[BehaviorGuidance] Mock LLM feedback generated for " + trigger.indicator + ".");
                    lastFeedbackSource = "mock_llm_disabled";
                    Complete(onComplete, GenerateMockFeedback(trigger), trigger.suggestedMessage);
                }
                else
                {
                    Debug.Log("[BehaviorGuidance] Template feedback used because LLM is disabled.");
                    lastFeedbackSource = "template_llm_disabled";
                    Complete(onComplete, trigger.suggestedMessage, "Check the current step and try again.");
                }

                yield break;
            }

            var apiKey = ResolveApiKey();
            if (string.IsNullOrEmpty(apiKey))
            {
                Debug.LogWarning("[BehaviorGuidance] OpenAI API key is missing. Falling back to local feedback.");
                lastFeedbackSource = "fallback_missing_api_key";
                Complete(onComplete, useMockWhenLLMDisabled ? GenerateMockFeedback(trigger) : trigger.suggestedMessage, trigger.suggestedMessage);
                yield break;
            }

            var input = BuildPrompt(trigger, taskContext);
            var imageDataUrl = "";
            if (includeGameViewScreenshot)
            {
                yield return CaptureGameViewScreenshot(value => imageDataUrl = value);
                if (!string.IsNullOrEmpty(imageDataUrl))
                {
                    Debug.Log("[BehaviorGuidance] Attached low-detail Game view screenshot to LLM request.");
                }
            }

            var payload = BuildRequestPayload(input, imageDataUrl);

            using (var request = CreateRequest(payload, apiKey))
            {
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    if (!string.IsNullOrEmpty(imageDataUrl))
                    {
                        Debug.LogWarning("[BehaviorGuidance] LLM request with screenshot failed. Retrying without screenshot: " + request.error + " / " + request.downloadHandler.text);
                        var retryPayload = BuildRequestPayload(input, "");
                        using (var retry = CreateRequest(retryPayload, apiKey))
                        {
                            yield return retry.SendWebRequest();
                            if (retry.result == UnityWebRequest.Result.Success)
                            {
                                var retryMessage = ExtractResponseText(retry.downloadHandler.text);
                                Debug.Log("[BehaviorGuidance] Real LLM feedback received from " + model + " without screenshot retry.");
                                lastFeedbackSource = string.IsNullOrEmpty(retryMessage) ? "fallback_empty_llm_response" : "llm_real_retry_without_screenshot";
                                Complete(onComplete, retryMessage, trigger.suggestedMessage);
                                yield break;
                            }

                            Debug.LogWarning("[BehaviorGuidance] LLM text-only retry failed: " + retry.error + " / " + retry.downloadHandler.text);
                        }
                    }

                    Debug.LogWarning("[BehaviorGuidance] LLM request failed. Falling back to local feedback: " + request.error + " / " + request.downloadHandler.text);
                    lastFeedbackSource = "fallback_llm_request_failed";
                    Complete(onComplete, useMockWhenLLMDisabled ? GenerateMockFeedback(trigger) : trigger.suggestedMessage, trigger.suggestedMessage);
                    yield break;
                }

                var message = ExtractResponseText(request.downloadHandler.text);
                if (string.IsNullOrEmpty(message))
                {
                    Debug.LogWarning("[BehaviorGuidance] LLM response was received, but no output text was parsed. Falling back to the draft hint.");
                }

                Debug.Log("[BehaviorGuidance] Real LLM feedback received from " + model + ".");
                lastFeedbackSource = string.IsNullOrEmpty(message) ? "fallback_empty_llm_response" : "llm_real";
                Complete(onComplete, message, trigger.suggestedMessage);
            }
        }

        private UnityWebRequest CreateRequest(string payload, string apiKey)
        {
            var request = new UnityWebRequest("https://api.openai.com/v1/responses", "POST");
            var bodyRaw = Encoding.UTF8.GetBytes(payload);
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.SetRequestHeader("Authorization", "Bearer " + apiKey);
            return request;
        }

        private string ResolveApiKey()
        {
            if (!string.IsNullOrEmpty(openAIApiKey))
            {
                return openAIApiKey;
            }

            if (!string.IsNullOrEmpty(apiKeyEnvironmentVariable))
            {
                return Environment.GetEnvironmentVariable(apiKeyEnvironmentVariable);
            }

            return "";
        }

        private string BuildPrompt(GuidanceTrigger trigger, string taskContext)
        {
            return "You are an electromagnetics VR lab tutor. "
                + "Return one short, supportive instructional hint for the learner's immediate next action. "
                + "Use one sentence under 24 words. No lists, no labels. "
                + "Use simple verbs: open, place, move, observe, compare, release, select. "
                + "Prefer a concrete physical action over an abstract outcome. "
                + "Prefer the current task goal and named objects over generic wording like 'current object'. "
                + "If a required object hint is provided, name that object or its plain-language equivalent. "
                + "Only tell the learner to open the charge box when the current task goal explicitly says open. "
                + "For an immersion step, tell the learner to move or place the solenoid inside the charge box. "
                + "Use the lab manual context as the authoritative source of experiment requirements when provided. "
                + "If the lab manual conflicts with the screenshot or draft hint, trust the lab manual and structured task context first. "
                + "If no lab manual is provided, avoid making claims that require hidden experiment instructions. "
                + "A low-detail Game view screenshot may be attached. Use it only as secondary visual context; trust the structured task context first. "
                + "Do not mention screenshots, images, or camera views to the learner. "
                + "Avoid vague system phrases like 'enable manipulation', 'enable changes', 'field objects', or 'current object' unless no object is known. "
                + "Do not simply repeat the draft message when it is generic. "
                + "If the learner is ahead of the required step, redirect them to the required step first. "
                + "Do not mention that a rule, detector, JSON, logger, prompt, API, or system module was triggered. "
                + "Do not invent objects that are not listed. "
                + "Feedback language: " + feedbackLanguage + ". "
                + "Scene: " + trigger.sceneName + ". "
                + "Step: " + trigger.stepId + ". "
                + BuildSceneObjectSemanticsContext()
                + "If object names are abstract VR affordances, explain the next practical interaction without over-literal physics claims. For magnetostatics, treat Chargebox as a state-setting or energizing station unless the manual clearly says otherwise. "
                + BuildLabManualContext()
                + "Task context: " + taskContext + " "
                + "Indicator: " + trigger.indicator + ". "
                + "Feedback type: " + trigger.feedbackType + ". "
                + "Observed behavior: " + trigger.observedBehavior + ". "
                + "Draft message: " + trigger.suggestedMessage;
        }

        private string BuildPolicyPrompt(string sceneMetadata, string fallbackTaskFlowJson)
        {
            return "You generate machine-readable task policy JSON for a Unity VR laboratory guidance system. "
                + "Return only one JSON object. No markdown, no code fence, no explanation. "
                + "The JSON schema is exactly: "
                + "{\"experimentId\":\"string\",\"sceneName\":\"string\",\"steps\":[{\"stepId\":\"S1\",\"goal\":\"short learner-facing goal\",\"actorObjectNameContains\":\"optional actor substring\",\"actorObjectNameContainsAny\":[\"optional actor substrings\"],\"targetObjectNameContains\":\"optional target substring\",\"targetObjectNameContainsAny\":[\"optional target substrings\"],\"expectedObjectNameContains\":\"legacy optional object substring\",\"expectedObjectNameContainsAny\":[\"legacy optional object substrings\"],\"expectedDetailContains\":\"legacy optional detail substring\",\"expectedDetailContainsAny\":[\"legacy optional detail substrings\"],\"expectedActionType\":\"mouse_down|trigger_enter|transform_moved\"}]}. "
                + "Fields ending in Contains must be a single JSON string or an empty string, never an array. Fields ending in ContainsAny must be JSON string arrays. "
                + "Use the lab manual as the authoritative source for the expected experiment procedure. "
                + "Use scene metadata only to choose detectable Unity object names and event types. "
                + "Use object semantic hints to interpret abstract VR affordances, especially when object names are physically misleading. "
                + "When writing learner-facing goals, describe abstract affordances functionally. For magnetostatics, say the Chargebox sets or energizes the current-carrying source; avoid saying it literally gives electric charge to the solenoid unless the manual explicitly says so. "
                + "Treat the fallback baseline JSON as an example of observable Unity affordances, not as a required answer key. You may change object coverage and order when the lab manual and scene metadata support a different policy. "
                + "Do not invent sensors, hidden variables, object names, or actions that are not detectable from the scene metadata. "
                + "Prefer three to six ordered steps, except Wave_Polarization may use two reliable trigger_enter steps when only LinearPolarizer/111 and QuarterPlate are observable. Make each step completeable by one detectable event. "
                + "Each step must represent exactly one observable learner action. Do not combine state setting and observation in one step: write a Chargebox/Up/Down trigger_enter step first, then a separate Cube/Visualization_Cube trigger_enter step. "
                + "For electrostatics, do not write goals like 'charge a second object and place it into the visualization cube' as one step; split that into two consecutive steps with different targets. "
                + "For object names, copy substrings exactly from the scene metadata. "
                + "Object-matching fields must contain Unity object-name substrings, not semantic role labels. For example, use Chargebox if the object is named Chargebox; do not write Current loader unless an object is actually named Current loader. "
                + "Some grabbable meshes have non-semantic child names such as 111. If scene metadata shows a semantic parent path such as LinearPolarizer/.../111, use the semantic parent substring LinearPolarizer for the policy; runtime events may include hierarchy paths. "
                + "Use actorObjectNameContains or actorObjectNameContainsAny for the object being moved, clicked, or manipulated. "
                + "Use targetObjectNameContains or targetObjectNameContainsAny for the region, container, field path, visualization area, or object that the actor enters or overlaps. "
                + "Do not mix distinct optical elements in a single actor list when the goal names one element. A step whose goal says linear polarizer must not include QuarterPlate as an actor option; a step whose goal says quarter-wave plate must include QuarterPlate. "
                + "For wave or polarization scenes, prefer trigger_enter steps into Cube or the observation area; do not require transform_moved pickup steps because nested optical meshes may not emit reliable movement events. "
                + "For Wave_Polarization specifically, use a two-step policy unless scene metadata clearly exposes a third distinct grabbable optical element: S1 linear polarizer actor LinearPolarizer or 111 enters Cube; S2 QuarterPlate enters Cube. Do not add vague required goals such as try another arrangement, different combination, or additional polarizer unless a separate object name exists for that action. "
                + "If a charging/current-direction station has target objects named Up, Down, Red, Blue, Positive, or Negative, keep the manipulated source object as the actor (for example Solenoid, Wire, Sphere, or Plane) and put the station/subregion names in targetObjectNameContainsAny. Do not use Chargebox or a charger station as the actor for these subregion steps. "
                + "Use transform_moved mainly for the first step where picking up or initially moving an actor object is enough evidence; transform_moved steps must use actor fields only and must leave targetObjectName fields empty because movement events do not observe a target object. Avoid later ordered steps that rely only on transform_moved because movement is noisy during VR manipulation. "
                + "Use trigger_enter when one object enters or overlaps a target region or container, and fill actor/target fields instead of relying on expectedDetailContains. "
                + "Do not make pure observation the only success condition unless it is represented by a detectable trigger_enter or mouse_down event. "
                + "Use mouse_down only for direct clicks/taps on a visible object. "
                + "Do not add current-direction or straight-wire steps unless the scene metadata exposes detectable current controls or wire objects and the lab manual requires them before observation. "
                + "If the lab manual is unavailable or incomplete, adapt the fallback baseline conservatively instead of guessing. "
                + "A lab manual PDF may be attached as an input file. Use it as the primary source if present. "
                + "The runtime monitor will reject events that do not match this JSON, so make the policy strict enough for sequence guidance but not impossible to complete. "
                + BuildStartupPolicyInstruction()
                + BuildSceneObjectSemanticsContext()
                + BuildPolicyLabManualContext()
                + "Scene metadata: " + sceneMetadata + " "
                + "Fallback baseline JSON: " + fallbackTaskFlowJson;
        }

        private string BuildPolicyRepairPrompt(string sceneMetadata, string fallbackTaskFlowJson, string rejectedJson, string reason)
        {
            return BuildPolicyPrompt(sceneMetadata, fallbackTaskFlowJson)
                + " Previous JSON was rejected because: " + reason + ". "
                + "Repair it by returning a new JSON object only. "
                + "Keep the JSON schema valid, use only object substrings visible in scene metadata, and keep each step detectable by one allowed event type. Singular Contains fields must be strings, and array values must use ContainsAny fields. Split compound goals into atomic observable steps, especially charge/set-state before visualize/observe. For station subregions such as Up, Down, Red, Blue, Positive, or Negative, the actor must be the manipulated source object, not Chargebox or the charger station. For Wave_Polarization, use trigger_enter into Cube, keep LinearPolarizer/111 steps separate from QuarterPlate steps, and remove vague arrangement/comparison steps if no distinct third object is visible. For trigger_enter steps, repair legacy object/detail matching into actorObjectName and targetObjectName fields when the relationship is observable. Do not add an object only because the fallback baseline contains it. "
                + "Rejected JSON: " + rejectedJson;
        }

        private void WriteRejectedPolicyDebugJson(string phase, string json, string reason)
        {
            if (!writeRejectedPolicyDebugJson)
            {
                return;
            }

            try
            {
                var fileName = (string.IsNullOrEmpty(rejectedPolicyFilePrefix) ? "behavior_guidance_policy_rejected_" : rejectedPolicyFilePrefix)
                    + DateTime.Now.ToString("yyyyMMdd_HHmmss")
                    + "_"
                    + (string.IsNullOrEmpty(phase) ? "rejected" : phase)
                    + ".json";
                var path = Path.Combine(Application.persistentDataPath, fileName);
                var content = "{\"timestamp\":\""
                    + DateTime.UtcNow.ToString("o")
                    + "\",\"phase\":\""
                    + Escape(phase)
                    + "\",\"reason\":\""
                    + Escape(reason)
                    + "\",\"policy\":"
                    + (string.IsNullOrWhiteSpace(json) ? "null" : json)
                    + "}";
                File.WriteAllText(path, content);
                Debug.LogWarning("[BehaviorGuidance] Rejected startup policy saved to " + path);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to write rejected startup policy: " + ex.Message);
            }
        }

        private string BuildStartupPolicyInstruction()
        {
            var instruction = string.IsNullOrWhiteSpace(startupPolicyInstruction)
                ? DefaultStartupPolicyInstruction
                : startupPolicyInstruction;

            if (LooksLikeLegacyMagneticPolicyInstruction(instruction))
            {
                instruction = DefaultStartupPolicyInstruction;
            }

            return "Instructor policy hint: " + NormalizeWhitespace(instruction) + " ";
        }

        private bool LooksLikeLegacyMagneticPolicyInstruction(string instruction)
        {
            return instruction.IndexOf("Solenoid, Chargebox, and Visualization_Cube", StringComparison.OrdinalIgnoreCase) >= 0
                || instruction.IndexOf("immerse it in the charge box", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private string BuildSceneObjectSemanticsContext()
        {
            return string.IsNullOrWhiteSpace(sceneObjectSemantics)
                ? ""
                : "Object semantic hints: " + NormalizeWhitespace(sceneObjectSemantics) + " ";
        }

        private string BuildPolicyLabManualContext()
        {
            if (includeLabManualFileInPolicyGeneration)
            {
                var manualFilePath = ResolveLabManualFilePathForPolicyGeneration();
                if (File.Exists(manualFilePath))
                {
                    return "A lab manual PDF is attached as input_file: " + Path.GetFileName(manualFilePath) + ". ";
                }
            }

            return BuildLabManualContext();
        }

        private string BuildLabManualContext()
        {
            var manual = ResolveLabManualText();
            return string.IsNullOrEmpty(manual) ? "" : "Lab manual context: " + manual + " ";
        }

        private string ResolveLabManualText()
        {
            if (!includeLabManualContext)
            {
                return "";
            }

            var manual = "";
            if (!string.IsNullOrWhiteSpace(labManualText))
            {
                manual = labManualText;
            }
            else if (!string.IsNullOrWhiteSpace(labManualPath))
            {
                manual = ReadLabManualFile();
            }

            if (string.IsNullOrWhiteSpace(manual))
            {
                return "";
            }

            manual = NormalizeWhitespace(manual);
            var limit = Mathf.Clamp(maxLabManualCharacters, 500, 20000);
            if (manual.Length > limit)
            {
                manual = manual.Substring(0, limit).TrimEnd() + " [truncated]";
            }

            return manual;
        }

        private string ReadLabManualFile()
        {
            var path = ResolveLabManualPath();
            if (Directory.Exists(path))
            {
                WarnLabManualOnce("Lab manual path points to a folder. It can auto-select a PDF for startup policy generation, but short feedback prompts can only inline plain text.");
                return "";
            }

            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                WarnLabManualOnce("Lab manual file was not found: " + labManualPath);
                return "";
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".pdf" || extension == ".docx" || extension == ".pptx")
            {
                WarnLabManualOnce("Lab manual path is set to " + extension + ". It can be attached to startup policy generation if enabled, but short feedback prompts can only inline plain text.");
                return "";
            }

            try
            {
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                WarnLabManualOnce("Failed to read lab manual file: " + ex.Message);
                return "";
            }
        }

        private string ResolveLabManualPath()
        {
            if (string.IsNullOrWhiteSpace(labManualPath))
            {
                return "";
            }

            var expanded = Environment.ExpandEnvironmentVariables(labManualPath.Trim());
            if (Path.IsPathRooted(expanded))
            {
                return expanded;
            }

            return Path.Combine(Application.streamingAssetsPath, expanded);
        }

        private string ResolveLabManualFilePathForPolicyGeneration()
        {
            var path = ResolveLabManualPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                return "";
            }

            if (File.Exists(path))
            {
                return path;
            }

            if (!Directory.Exists(path))
            {
                return "";
            }

            var pdfs = Directory.GetFiles(path, "*.pdf");
            if (pdfs.Length == 0)
            {
                return "";
            }

            var sceneName = SceneManager.GetActiveScene().name.ToLowerInvariant();
            var preferredKeyword = "";
            if (sceneName.Contains("magnetic"))
            {
                preferredKeyword = "magnet";
            }
            else if (sceneName.Contains("electric"))
            {
                preferredKeyword = "electro";
            }
            else if (sceneName.Contains("wave") || sceneName.Contains("polar"))
            {
                preferredKeyword = "wave";
            }

            if (!string.IsNullOrEmpty(preferredKeyword))
            {
                foreach (var pdf in pdfs)
                {
                    if (Path.GetFileName(pdf).ToLowerInvariant().Contains(preferredKeyword))
                    {
                        return pdf;
                    }
                }
            }

            foreach (var pdf in pdfs)
            {
                var fileName = Path.GetFileName(pdf).ToLowerInvariant();
                if (!fileName.Contains("primer") && !fileName.Contains("intro"))
                {
                    return pdf;
                }
            }

            return pdfs[0];
        }

        private string BuildPolicyManualFileDataUrl(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return "";
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".pdf")
            {
                return "";
            }

            try
            {
                var fileInfo = new FileInfo(path);
                var maxBytes = Mathf.Clamp(maxLabManualFileBytes, 100000, 50000000);
                if (fileInfo.Length > maxBytes)
                {
                    WarnLabManualOnce("Lab manual PDF is larger than the configured upload limit: " + path);
                    return "";
                }

                var bytes = File.ReadAllBytes(path);
                return "data:application/pdf;base64," + Convert.ToBase64String(bytes);
            }
            catch (Exception ex)
            {
                WarnLabManualOnce("Failed to attach lab manual PDF: " + ex.Message);
                return "";
            }
        }

        private void WarnLabManualOnce(string message)
        {
            if (labManualWarningShown)
            {
                return;
            }

            labManualWarningShown = true;
            Debug.LogWarning("[BehaviorGuidance] " + message);
        }

        private string BuildRequestPayload(string input, string imageDataUrl)
        {
            return BuildRequestPayload(input, imageDataUrl, maxOutputTokens, "", "");
        }

        private string BuildRequestPayload(string input, string imageDataUrl, int outputTokenLimit, string fileDataUrl, string fileName)
        {
            if (string.IsNullOrEmpty(imageDataUrl) && string.IsNullOrEmpty(fileDataUrl))
            {
                return "{\"model\":\"" + Escape(model) + "\",\"input\":\"" + Escape(input) + "\",\"max_output_tokens\":" + outputTokenLimit + "}";
            }

            var builder = new StringBuilder();
            builder.Append("{\"model\":\"");
            builder.Append(Escape(model));
            builder.Append("\",\"input\":[{\"role\":\"user\",\"content\":[");
            builder.Append("{\"type\":\"input_text\",\"text\":\"");
            builder.Append(Escape(input));
            builder.Append("\"}");

            if (!string.IsNullOrEmpty(fileDataUrl))
            {
                builder.Append(",{\"type\":\"input_file\",\"filename\":\"");
                builder.Append(Escape(string.IsNullOrEmpty(fileName) ? "lab_manual.pdf" : fileName));
                builder.Append("\",\"file_data\":\"");
                builder.Append(Escape(fileDataUrl));
                builder.Append("\"}");
            }

            if (!string.IsNullOrEmpty(imageDataUrl))
            {
                builder.Append(",{\"type\":\"input_image\",\"image_url\":\"");
                builder.Append(Escape(imageDataUrl));
                builder.Append("\",\"detail\":\"");
                builder.Append(Escape(NormalizeScreenshotDetail()));
                builder.Append("\"}");
            }

            builder.Append("]}],\"max_output_tokens\":");
            builder.Append(outputTokenLimit);
            builder.Append("}");
            return builder.ToString();
        }

        private IEnumerator CaptureGameViewScreenshot(Action<string> onComplete)
        {
            yield return new WaitForEndOfFrame();

            Texture2D screenshot = null;
            Texture2D encodedTexture = null;

            try
            {
                screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                if (screenshot == null)
                {
                    onComplete?.Invoke("");
                }
                else
                {
                    encodedTexture = ResizeForLLM(screenshot);
                    var quality = Mathf.Clamp(screenshotJpegQuality, 35, 85);
                    var bytes = encodedTexture.EncodeToJPG(quality);
                    onComplete?.Invoke("data:image/jpeg;base64," + Convert.ToBase64String(bytes));
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[BehaviorGuidance] Failed to capture Game view screenshot for LLM: " + ex.Message);
                onComplete?.Invoke("");
            }
            finally
            {
                if (encodedTexture != null && encodedTexture != screenshot)
                {
                    Destroy(encodedTexture);
                }

                if (screenshot != null)
                {
                    Destroy(screenshot);
                }
            }
        }

        private Texture2D ResizeForLLM(Texture2D source)
        {
            var maxDimension = Mathf.Clamp(screenshotMaxDimension, 128, 1024);
            var maxSide = Mathf.Max(source.width, source.height);
            if (maxSide <= maxDimension)
            {
                return source;
            }

            var scale = maxDimension / (float)maxSide;
            var width = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
            var height = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
            var temporary = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;

            try
            {
                Graphics.Blit(source, temporary);
                RenderTexture.active = temporary;
                var resized = new Texture2D(width, height, TextureFormat.RGB24, false);
                resized.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                resized.Apply();
                return resized;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);
            }
        }

        private string NormalizeScreenshotDetail()
        {
            if (screenshotDetail == "high" || screenshotDetail == "auto")
            {
                return screenshotDetail;
            }

            return "low";
        }

        private string GenerateMockFeedback(GuidanceTrigger trigger)
        {
            if (trigger.feedbackType == "next_step_hint" || trigger.indicator == "wrong_sequence_detection")
            {
                return "You may be ahead of the task. Finish the required step first, then return to this object.";
            }

            if (trigger.indicator == "repeated_ineffective_action")
            {
                return "Pause and compare the object position with the task goal before repeating the same move.";
            }

            if (trigger.indicator == "hesitation_detection")
            {
                return "Look for the object named in the current instruction, then interact with it first.";
            }

            if (trigger.feedbackType == "conceptual_hint" || trigger.feedbackType == "on_demand_hint")
            {
                return "Use the current instruction to choose the next object, then compare its effect on the field pattern.";
            }

            return trigger.suggestedMessage;
        }

        private string ExtractResponseText(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return "";
            }

            var outputIndex = json.IndexOf("output_text", StringComparison.Ordinal);
            var text = FindJsonStringValue(json, "text", outputIndex >= 0 ? outputIndex : 0);
            if (!string.IsNullOrEmpty(text))
            {
                return text.Trim();
            }

            text = FindJsonStringValue(json, "output_text", 0);
            return string.IsNullOrEmpty(text) ? "" : text.Trim();
        }

        private string ExtractJsonObject(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "";
            }

            var trimmed = value.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                var firstNewLine = trimmed.IndexOf('\n');
                var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
                if (firstNewLine >= 0 && lastFence > firstNewLine)
                {
                    trimmed = trimmed.Substring(firstNewLine + 1, lastFence - firstNewLine - 1).Trim();
                }
            }

            var first = trimmed.IndexOf('{');
            var last = trimmed.LastIndexOf('}');
            if (first < 0 || last < first)
            {
                return "";
            }

            return trimmed.Substring(first, last - first + 1);
        }

        private string NormalizeTaskPolicyJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return "";
            }

            var normalized = json;
            normalized = MoveArrayValueToAnyField(normalized, "actorObjectNameContains", "actorObjectNameContainsAny");
            normalized = MoveArrayValueToAnyField(normalized, "targetObjectNameContains", "targetObjectNameContainsAny");
            normalized = MoveArrayValueToAnyField(normalized, "expectedObjectNameContains", "expectedObjectNameContainsAny");
            normalized = MoveArrayValueToAnyField(normalized, "expectedDetailContains", "expectedDetailContainsAny");
            return normalized;
        }

        private string MoveArrayValueToAnyField(string json, string singularField, string anyField)
        {
            if (string.IsNullOrEmpty(json))
            {
                return "";
            }

            var pattern = "\"" + Regex.Escape(singularField) + "\"\\s*:\\s*\\[";
            return Regex.Replace(json, pattern, "\"" + anyField + "\":[");
        }

        private bool PolicyNeedsRepair(string generatedJson, string fallbackJson, string sceneMetadata, out string reason)
        {
            reason = "";

            var generated = ParseTaskFlowConfig(generatedJson);
            if (generated == null || generated.steps == null || generated.steps.Length == 0)
            {
                reason = "generated policy has no steps";
                return true;
            }

            if (generated.steps.Length > 8)
            {
                reason = "generated policy has too many steps for lightweight runtime monitoring";
                return true;
            }

            var usedStepIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var step in generated.steps)
            {
                if (step == null || string.IsNullOrWhiteSpace(step.stepId) || string.IsNullOrWhiteSpace(step.goal))
                {
                    reason = "generated policy has an empty step id or goal";
                    return true;
                }

                if (!usedStepIds.Add(step.stepId.Trim()))
                {
                    reason = "generated policy has duplicate step id " + step.stepId;
                    return true;
                }

                if (string.IsNullOrWhiteSpace(step.expectedActionType) || !IsAllowedPolicyAction(step.expectedActionType))
                {
                    reason = "step " + step.stepId + " has an invalid expectedActionType";
                    return true;
                }

                if (PolicySceneLooksLikeWavePolarization(generated)
                    && step.expectedActionType == "transform_moved")
                {
                    reason = "wave/polarization policy step " + step.stepId + " uses transform_moved; use trigger_enter into Cube or the observation area for reliable runtime monitoring";
                    return true;
                }

                if (StepGoalLooksCompoundObservable(step))
                {
                    reason = "step " + step.stepId + " combines state-setting and observation targets in one event step; split it into separate observable trigger_enter steps";
                    return true;
                }

                if (StepGoalObjectTokensConflict(step))
                {
                    reason = "step " + step.stepId + " mixes an optical element named in the goal with a different actor object; keep linear polarizer and QuarterPlate steps separate";
                    return true;
                }

                if (PolicySceneLooksLikeWavePolarization(generated)
                    && StepGoalLooksVagueWaveArrangement(step))
                {
                    reason = "wave/polarization policy step " + step.stepId + " is a vague arrangement or comparison goal without a distinct new observable object; use only concrete actor -> Cube trigger_enter steps";
                    return true;
                }

                if (step.expectedActionType == "trigger_enter"
                    && (!HasStepActorToken(step) || !HasStepTargetToken(step)))
                {
                    reason = "trigger_enter step " + step.stepId + " must include actorObjectName and targetObjectName substrings";
                    return true;
                }

                if (StepUsesStationActorForStateSubregion(step))
                {
                    reason = "state-subregion step " + step.stepId + " uses a station such as Chargebox as actor; use the manipulated source object as actor and Up/Down or equivalent subregion as target";
                    return true;
                }

                if (CollectStepObjectTokens(step).Count == 0)
                {
                    reason = "step " + step.stepId + " has no expected object substring";
                    return true;
                }

                var allowedTokens = CollectAllowedObjectTokens(sceneMetadata, fallbackJson);
                foreach (var token in CollectStepObjectTokens(step))
                {
                    if (!ObjectTokenMatchesAllowed(token, allowedTokens))
                    {
                        reason = "step " + step.stepId + " uses object substring '" + token + "' that is not present in scene metadata or fallback object names";
                        return true;
                    }
                }
            }

            return false;
        }

        private bool PolicySceneLooksLikeWavePolarization(TaskFlowConfig config)
        {
            if (config == null)
            {
                return false;
            }

            var scene = string.IsNullOrEmpty(config.sceneName) ? "" : config.sceneName.ToLowerInvariant();
            var experiment = string.IsNullOrEmpty(config.experimentId) ? "" : config.experimentId.ToLowerInvariant();
            return scene.Contains("wave")
                || scene.Contains("polar")
                || experiment.Contains("wave")
                || experiment.Contains("polar");
        }

        private bool StepGoalObjectTokensConflict(TaskStep step)
        {
            if (step == null || string.IsNullOrWhiteSpace(step.goal))
            {
                return false;
            }

            var goal = step.goal.ToLowerInvariant();
            var actorTokens = CollectStepActorTokens(step);
            var goalMentionsLinear = GoalContainsAny(goal, new[] { "linear polarizer", "linear-polarizer" });
            var goalMentionsQuarter = GoalContainsAny(goal, new[] { "quarterplate", "quarter plate", "quarter-wave", "quarter wave" });
            var actorContainsQuarter = TokenListContainsAny(actorTokens, new[] { "quarterplate", "quarter plate", "quarter-wave", "quarter wave" });

            if (goalMentionsLinear && !goalMentionsQuarter && actorContainsQuarter)
            {
                return true;
            }

            if (goalMentionsQuarter && !actorContainsQuarter)
            {
                return true;
            }

            return false;
        }

        private bool StepGoalLooksCompoundObservable(TaskStep step)
        {
            if (step == null || string.IsNullOrWhiteSpace(step.goal))
            {
                return false;
            }

            var goal = step.goal.ToLowerInvariant();
            var hasConnector = goal.Contains(" and ")
                || goal.Contains(";")
                || goal.Contains(",");

            if (!hasConnector)
            {
                return false;
            }

            var hasStateSetting = GoalContainsAny(goal, new[]
            {
                "charge",
                "recharg",
                "energiz",
                "set current",
                "set charge",
                "polarity",
                "current direction",
                "current state"
            });

            var hasObservation = GoalContainsAny(goal, new[]
            {
                "visualization",
                "visualisation",
                "observe",
                "field lines",
                "cube"
            });

            if (!hasStateSetting || !hasObservation)
            {
                return false;
            }

            var targetTokens = CollectStepTargetTokens(step);
            var targetsStateStation = TokenListContainsAny(targetTokens, new[]
            {
                "chargebox",
                "charge box",
                "up",
                "down",
                "red",
                "blue",
                "positive",
                "negative"
            });

            var targetsObservationArea = TokenListContainsAny(targetTokens, new[]
            {
                "visualization",
                "visualisation",
                "cube",
                "observation"
            });

            return targetsStateStation && targetsObservationArea;
        }

        private bool StepGoalLooksVagueWaveArrangement(TaskStep step)
        {
            if (step == null || string.IsNullOrWhiteSpace(step.goal))
            {
                return false;
            }

            var goal = step.goal.ToLowerInvariant();
            var asksForExploration = GoalContainsAny(goal, new[]
            {
                "try",
                "different",
                "another",
                "additional",
                "combination",
                "combinations",
                "arrangement",
                "arrangements",
                "compare",
                "comparison"
            });

            return asksForExploration;
        }

        private bool StepUsesStationActorForStateSubregion(TaskStep step)
        {
            if (step == null || step.expectedActionType != "trigger_enter")
            {
                return false;
            }

            var actorTokens = CollectStepActorTokens(step);
            var targetTokens = CollectStepTargetTokens(step);
            var actorIsStation = TokenListContainsAny(actorTokens, new[]
            {
                "chargebox",
                "charge box",
                "charger",
                "loader"
            });

            var actorHasManipulatedObject = TokenListContainsAny(actorTokens, new[]
            {
                "solenoid",
                "wire",
                "sphere",
                "plane",
                "polarizer",
                "quarter"
            });

            var targetIsStateSubregion = TokenListContainsAny(targetTokens, new[]
            {
                "up",
                "down",
                "red",
                "blue",
                "positive",
                "negative"
            });

            return actorIsStation && targetIsStateSubregion && !actorHasManipulatedObject;
        }

        private bool GoalContainsAny(string goal, string[] fragments)
        {
            if (string.IsNullOrEmpty(goal) || fragments == null)
            {
                return false;
            }

            foreach (var fragment in fragments)
            {
                if (!string.IsNullOrEmpty(fragment)
                    && goal.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private bool TokenListContainsAny(List<string> tokens, string[] fragments)
        {
            if (tokens == null || fragments == null)
            {
                return false;
            }

            foreach (var token in tokens)
            {
                if (string.IsNullOrWhiteSpace(token))
                {
                    continue;
                }

                foreach (var fragment in fragments)
                {
                    if (!string.IsNullOrWhiteSpace(fragment)
                        && token.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private TaskFlowConfig ParseTaskFlowConfig(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<TaskFlowConfig>(json);
            }
            catch
            {
                return null;
            }
        }

        private bool IsAllowedPolicyAction(string actionType)
        {
            return actionType == "mouse_down"
                || actionType == "trigger_enter"
                || actionType == "transform_moved";
        }

        private bool HasStepActorToken(TaskStep step)
        {
            return step != null
                && (!string.IsNullOrWhiteSpace(step.actorObjectNameContains)
                    || HasAnyToken(step.actorObjectNameContainsAny));
        }

        private bool HasStepTargetToken(TaskStep step)
        {
            return step != null
                && (!string.IsNullOrWhiteSpace(step.targetObjectNameContains)
                    || HasAnyToken(step.targetObjectNameContainsAny));
        }

        private bool HasAnyToken(string[] tokens)
        {
            if (tokens == null)
            {
                return false;
            }

            foreach (var token in tokens)
            {
                if (!string.IsNullOrWhiteSpace(token))
                {
                    return true;
                }
            }

            return false;
        }

        private List<string> CollectAllowedObjectTokens(string sceneMetadata, string fallbackJson)
        {
            var tokens = new List<string>();

            foreach (var name in FindJsonStringValues(sceneMetadata, "name"))
            {
                AddUniqueToken(tokens, name);
            }

            var fallback = ParseTaskFlowConfig(fallbackJson);
            foreach (var token in CollectEssentialFallbackTokens(fallback))
            {
                AddUniqueToken(tokens, token);
            }

            return tokens;
        }

        private bool ObjectTokenMatchesAllowed(string token, List<string> allowedTokens)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return true;
            }

            if (allowedTokens == null || allowedTokens.Count == 0)
            {
                return false;
            }

            var normalized = token.Trim();
            foreach (var allowed in allowedTokens)
            {
                if (string.IsNullOrWhiteSpace(allowed))
                {
                    continue;
                }

                if (allowed.IndexOf(normalized, StringComparison.OrdinalIgnoreCase) >= 0
                    || normalized.IndexOf(allowed, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private List<string> FindJsonStringValues(string json, string key)
        {
            var values = new List<string>();
            if (string.IsNullOrWhiteSpace(json) || string.IsNullOrEmpty(key))
            {
                return values;
            }

            var marker = "\"" + key + "\"";
            var searchIndex = 0;
            while (searchIndex < json.Length)
            {
                var keyIndex = json.IndexOf(marker, searchIndex, StringComparison.Ordinal);
                if (keyIndex < 0)
                {
                    break;
                }

                var colonIndex = json.IndexOf(':', keyIndex + marker.Length);
                if (colonIndex < 0)
                {
                    break;
                }

                var valueIndex = colonIndex + 1;
                while (valueIndex < json.Length && char.IsWhiteSpace(json[valueIndex]))
                {
                    valueIndex++;
                }

                if (valueIndex < json.Length && json[valueIndex] == '"')
                {
                    AddUniqueToken(values, ReadJsonString(json, valueIndex + 1));
                }

                searchIndex = valueIndex + 1;
            }

            return values;
        }

        private List<string> CollectEssentialFallbackTokens(TaskFlowConfig config)
        {
            var tokens = new List<string>();
            if (config == null || config.steps == null)
            {
                return tokens;
            }

            foreach (var step in config.steps)
            {
                foreach (var token in CollectStepObjectTokens(step))
                {
                    AddUniqueToken(tokens, token);
                }
            }

            return tokens;
        }

        private List<string> CollectFallbackStepMarkers(TaskFlowConfig config)
        {
            var markers = new List<string>();
            if (config == null || config.steps == null)
            {
                return markers;
            }

            foreach (var step in config.steps)
            {
                var marker = ChooseStepMarkerToken(step);
                if (!string.IsNullOrEmpty(marker))
                {
                    AddUniqueToken(markers, marker);
                }
            }

            return markers;
        }

        private string ChooseStepMarkerToken(TaskStep step)
        {
            var tokens = CollectStepObjectTokens(step);
            if (tokens.Count == 0)
            {
                return "";
            }

            foreach (var token in tokens)
            {
                var lower = token.ToLowerInvariant();
                if (lower.Contains("charge")
                    || lower.Contains("visual")
                    || lower.Contains("cube")
                    || lower.Contains("polar")
                    || lower.Contains("plate")
                    || lower.Contains("sphere")
                    || lower.Contains("wire")
                    || lower.Contains("target")
                    || lower.Contains("area"))
                {
                    return token;
                }
            }

            return tokens[0];
        }

        private bool GeneratedPolicyContainsObjectToken(TaskFlowConfig generated, string token)
        {
            return FirstGeneratedStepIndexContaining(generated, token) >= 0;
        }

        private int FirstGeneratedStepIndexContaining(TaskFlowConfig generated, string token)
        {
            if (generated == null || generated.steps == null || string.IsNullOrWhiteSpace(token))
            {
                return -1;
            }

            for (var i = 0; i < generated.steps.Length; i++)
            {
                var tokens = CollectStepObjectTokens(generated.steps[i]);
                foreach (var candidate in tokens)
                {
                    if (candidate.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0
                        || token.IndexOf(candidate, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        private List<string> CollectStepObjectTokens(TaskStep step)
        {
            var tokens = new List<string>();
            if (step == null)
            {
                return tokens;
            }

            AddUniqueToken(tokens, step.actorObjectNameContains);
            if (step.actorObjectNameContainsAny != null)
            {
                foreach (var token in step.actorObjectNameContainsAny)
                {
                    AddUniqueToken(tokens, token);
                }
            }

            AddUniqueToken(tokens, step.targetObjectNameContains);
            if (step.targetObjectNameContainsAny != null)
            {
                foreach (var token in step.targetObjectNameContainsAny)
                {
                    AddUniqueToken(tokens, token);
                }
            }

            AddUniqueToken(tokens, step.expectedObjectNameContains);
            if (step.expectedObjectNameContainsAny != null)
            {
                foreach (var token in step.expectedObjectNameContainsAny)
                {
                    AddUniqueToken(tokens, token);
                }
            }

            return tokens;
        }

        private List<string> CollectStepActorTokens(TaskStep step)
        {
            var tokens = new List<string>();
            if (step == null)
            {
                return tokens;
            }

            AddUniqueToken(tokens, step.actorObjectNameContains);
            if (step.actorObjectNameContainsAny != null)
            {
                foreach (var token in step.actorObjectNameContainsAny)
                {
                    AddUniqueToken(tokens, token);
                }
            }

            AddUniqueToken(tokens, step.expectedObjectNameContains);
            if (step.expectedObjectNameContainsAny != null)
            {
                foreach (var token in step.expectedObjectNameContainsAny)
                {
                    AddUniqueToken(tokens, token);
                }
            }

            return tokens;
        }

        private List<string> CollectStepTargetTokens(TaskStep step)
        {
            var tokens = new List<string>();
            if (step == null)
            {
                return tokens;
            }

            AddUniqueToken(tokens, step.targetObjectNameContains);
            if (step.targetObjectNameContainsAny != null)
            {
                foreach (var token in step.targetObjectNameContainsAny)
                {
                    AddUniqueToken(tokens, token);
                }
            }

            return tokens;
        }

        private void AddUniqueToken(List<string> tokens, string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            var normalized = token.Trim();
            foreach (var existing in tokens)
            {
                if (string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            tokens.Add(normalized);
        }

        private string FindJsonStringValue(string json, string key, int startIndex)
        {
            var keyMarker = "\"" + key + "\"";
            var keyIndex = json.IndexOf(keyMarker, Mathf.Clamp(startIndex, 0, json.Length), StringComparison.Ordinal);
            if (keyIndex < 0)
            {
                return "";
            }

            var colonIndex = json.IndexOf(':', keyIndex + keyMarker.Length);
            if (colonIndex < 0)
            {
                return "";
            }

            var valueIndex = colonIndex + 1;
            while (valueIndex < json.Length && char.IsWhiteSpace(json[valueIndex]))
            {
                valueIndex++;
            }

            if (valueIndex >= json.Length || json[valueIndex] != '"')
            {
                return "";
            }

            return ReadJsonString(json, valueIndex + 1);
        }

        private string ReadJsonString(string json, int index)
        {
            var builder = new StringBuilder();
            var escaping = false;

            for (var i = index; i < json.Length; i++)
            {
                var c = json[i];
                if (escaping)
                {
                    if (c == 'n') builder.Append('\n');
                    else if (c == 'r') builder.Append('\r');
                    else if (c == 't') builder.Append('\t');
                    else if (c == 'u' && i + 4 < json.Length && IsHex(json[i + 1]) && IsHex(json[i + 2]) && IsHex(json[i + 3]) && IsHex(json[i + 4]))
                    {
                        var code = (FromHex(json[i + 1]) << 12)
                            + (FromHex(json[i + 2]) << 8)
                            + (FromHex(json[i + 3]) << 4)
                            + FromHex(json[i + 4]);
                        builder.Append((char)code);
                        i += 4;
                    }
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

            return builder.ToString().Trim();
        }

        private void Complete(Action<string> onComplete, string message, string fallback)
        {
            var normalized = NormalizeFeedback(message);
            if (string.IsNullOrEmpty(normalized))
            {
                normalized = NormalizeFeedback(fallback);
            }

            onComplete?.Invoke(string.IsNullOrEmpty(normalized) ? "Check the current step and try again." : normalized);
        }

        private string NormalizeFeedback(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return "";
            }

            var normalized = message.Replace("\r", " ").Replace("\n", " ").Trim();
            while (normalized.Contains("  "))
            {
                normalized = normalized.Replace("  ", " ");
            }

            if (maxFeedbackCharacters > 0 && normalized.Length > maxFeedbackCharacters)
            {
                normalized = normalized.Substring(0, maxFeedbackCharacters).TrimEnd() + "...";
            }

            return normalized;
        }

        private string NormalizeWhitespace(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }

            var normalized = value.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            while (normalized.Contains("  "))
            {
                normalized = normalized.Replace("  ", " ");
            }

            return normalized;
        }

        private bool IsHex(char c)
        {
            return (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'f')
                || (c >= 'A' && c <= 'F');
        }

        private int FromHex(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            return c - 'A' + 10;
        }

        private string Escape(string value)
        {
            return string.IsNullOrEmpty(value)
                ? ""
                : value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r");
        }
    }
}


