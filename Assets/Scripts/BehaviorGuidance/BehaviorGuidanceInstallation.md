# Behavior Guidance Installation, Transfer, and Evaluation Guide

## Purpose

The Behavior Guidance module is a thesis prototype for behavior-aware adaptive guidance in Unity VR electromagnetics laboratories. It records observable learner interactions as an actor-target event stream, asks an LLM to generate a scene-specific startup task policy from scene metadata and lab manual context, detects problematic behavior, and generates short feedback through either OpenAI API calls or local mock guidance.

## Included Files

- `Assets/Scripts/BehaviorGuidance`: runtime scripts for logging, task-flow matching, rule detection, LLM feedback, UI feedback, and evaluation metrics.
- `Assets/Editor/BehaviorGuidanceInstaller.cs`: Unity Editor installer and portable package exporter.
- `Assets/StreamingAssets/behavior_task_flow_*.json`: fallback task policies for the three existing experiments.
- `BehaviorGuidancePortable.unitypackage`: portable export produced at the project root by the package exporter.

The portable package intentionally does not include personal OpenAI API keys, local lab manual paths, generated logs, or generated policy files.

## Installing In The Current Project

1. Open a target experiment scene in Unity.
2. Select `Tools > Behavior Guidance > Install In Current Scene`.
3. Select `Tools > Behavior Guidance > Add Probes To Scene Objects`.
4. Configure the `GuidanceSystem` Inspector fields described below.
5. Press Play and test the scene.

For the existing EMVRLABS project, use `Tools > Behavior Guidance > Install Or Sync In All Experiment Scenes` to refresh:

- `Static_Magnetic_Field`
- `Static_Electric_Field`
- `Wave_Polarization`

## Exporting A Portable Package

Use `Tools > Behavior Guidance > Export Portable Unity Package`.

Unity exports `BehaviorGuidancePortable.unitypackage` at the project root. Import this package into another Unity project, then run the installer in the target scene. After import, the receiving project should configure its own API key source, lab manual path, and scene-specific object probes.

Before sharing the package or project folder, check that no private values remain in scene files:

- `BehaviorGuidanceLLMClient.openAIApiKey` should be blank.
- `BehaviorGuidanceLLMClient.labManualPath` should be blank or point to a non-personal relative/resource location.
- Persistent logs under `Application.persistentDataPath` should not be bundled unless they are intentionally anonymized evidence files.

## Configuring A New Scene

For a new experiment scene:

1. Import the portable package.
2. Open the target scene and run `Tools > Behavior Guidance > Install In Current Scene`.
3. Run `Tools > Behavior Guidance > Add Probes To Scene Objects`.
4. Manually add `BehaviorGuidanceProbe` to any important grabbable object, button, charger, container, or observation region that the automatic pass missed.
5. Optional baseline only: create or copy a task-flow JSON under `Assets/StreamingAssets`.
6. Use actor/target fields for relationship events:

```json
{
  "stepId": "S2",
  "goal": "Move the active object into the target region.",
  "actorObjectNameContains": "Solenoid",
  "targetObjectNameContains": "Chargebox",
  "expectedActionType": "trigger_enter"
}
```

For thesis-mode transfer runs, the JSON file is a fallback scaffold. The active runtime policy should be generated at startup by the LLM from scene metadata and the lab manual.

## LLM Mode

The system can run in two modes:

- Mock mode: no API key required. Useful for offline demonstrations and baseline testing.
- OpenAI mode: enable `Use LLM` on `BehaviorGuidanceLLMClient` and provide an API key or an environment variable such as `OPENAI_API_KEY`.

Recommended private-key setup:

1. Leave `Open AIApi Key` blank in the Unity Inspector.
2. Set `Api Key Environment Variable` to `OPENAI_API_KEY`.
3. Configure the key in the operating system or development environment instead of saving it inside a Unity scene.
4. Set `Lab Manual Path` only on the local machine before a demo run. Do not export or share a scene with a personal absolute path.

At startup, the system can send scene metadata, fallback JSON, and the selected lab manual PDF to the LLM to generate a task policy. If generation fails, the fallback JSON remains active.

For thesis-mode experiments, keep `BehaviorGuidanceSystem > Require Startup Policy For Monitoring` enabled. With this setting, Unity does not silently use the fallback policy as the active guidance logic when LLM policy generation fails. Monitoring remains paused until a generated startup policy is applied. The status overlay will show `Guidance Preparing`, `Guidance Active`, `Guidance Standby`, `Guidance Not Ready`, or `Guidance Complete`.

For baseline or debugging runs, disable `Require Startup Policy For Monitoring` or disable `Generate Task Policy On Start`. This lets the scene use the local fallback JSON without making it the claimed transferable LLM policy.

Press `F8` during Play Mode to put the guidance system into standby or resume it.

## Thesis Evaluation Outputs

The module writes two evidence files under Unity `Application.persistentDataPath`:

- `behavior_guidance_*.jsonl`: event log, trigger log, and session summaries.
- `behavior_guidance_metrics_*.json`: thesis-facing evaluation summary.

The metrics summary includes:

- task completion status and completion time
- total learner events
- progress, no-progress, wrong-sequence, invalid, ignored, and completed event counts
- hesitation, repeated ineffective action, wrong-sequence, and on-demand help trigger counts
- automatic intervention count
- recovery-after-intervention count
- progress count by task step

Use `Tools > Behavior Guidance > Copy Latest Log Tail` after a run to copy readable evidence lines, including `EVENT`, `TRIGGER`, `FEEDBACK`, and `SUMMARY` records. A useful thesis evidence chain is:

1. `EVENT ... wrong_sequence`
2. `TRIGGER ... wrong_sequence_detection`
3. `FEEDBACK ... source=llm_real`
4. later `EVENT ... progress`

Press `Ctrl+Shift+T` during Play Mode to write a manual session summary and metrics snapshot.

## Runtime Debug Hotkeys

The debug hotkeys require `Ctrl+Shift` so normal VR movement keys such as `WASD` do not accidentally trigger tests:

- `Ctrl+Shift+P`: manual progress event
- `Ctrl+Shift+H`: manual hesitation trigger
- `Ctrl+Shift+R`: repeated ineffective action test
- `Ctrl+Shift+I`: invalid action test
- `Ctrl+Shift+S`: wrong sequence test
- `Ctrl+Shift+L`: on-demand help test
- `Ctrl+Shift+T`: write a session summary snapshot
- `F8`: toggle guidance standby/resume

## Portability Limits

The guidance module is portable as a software layer, but a target scene still needs observable Unity affordances:

- colliders or trigger volumes
- meaningful object names or configured task-flow substrings
- probes on actor objects or target regions
- a detectable task policy using `mouse_down`, `transform_moved`, or `trigger_enter`
- a lab manual or equivalent instructional context for startup policy generation
- an LLM API configuration if real feedback is required

If the target scene has no colliders, no stable object names, or no observable relation between actor and target objects, the module can still be imported but cannot infer meaningful learner behavior without scene adaptation.

The current implementation is best described as a transferable research prototype: it is packaged, documented, and installable through a Unity Editor menu, but a new project still requires object-probe placement and a short verification pass.
