# Behavior Guidance Module Overview

This module adds LLM-assisted, behavior-aware instructional support to EMVRLABS scenes.

## Portable Structure

The implementation is shared across scenes through scripts under `Assets/Scripts/BehaviorGuidance`.
Each Unity scene only needs a `GuidanceSystem` scene object and a `GuidanceFeedbackCanvas` scene object.
The same scripts can therefore be installed into `Static_Electric_Field`, `Static_Magnetic_Field`, and `Wave_Polarization` without copying logic by hand.

The installer is available from Unity's top menu:

- `Tools > Behavior Guidance > Install In Current Scene`: add or refresh the system in the open scene.
- `Tools > Behavior Guidance > Add Probes To Scene Objects`: add object interaction probes in the open scene.
- `Tools > Behavior Guidance > Install Or Sync In All Experiment Scenes`: open the three experiment scenes, install or refresh the guidance system, add probes, save each scene, and return to the original scene.
- `Tools > Behavior Guidance > Export Portable Unity Package`: export the runtime scripts, installer, and fallback task-flow JSON files as `BehaviorGuidancePortable.unitypackage`.

When the multi-scene installer is run from a scene that already has LLM settings, it copies reusable settings such as model, API-key source, screenshot mode, and lab manual path to the other scenes. Before exporting the project to another machine, clear the Inspector API key and prefer an environment variable such as `OPENAI_API_KEY`.

The latest portable package should not contain a saved personal API key or a personal absolute lab manual path. Configure those values locally after importing the package.

Detailed transfer and evaluation instructions are in `Assets/Scripts/BehaviorGuidance/BehaviorGuidanceInstallation.md`.

## Runtime Flow

1. `BehaviorGuidanceProbe` records learner interactions on experiment objects, including `actorObjectName -> targetObjectName` for trigger relationships.
2. `BehaviorGuidanceLogger` writes event records and session summaries to JSONL while keeping the legacy `objectName` field as the actor alias.
3. `BehaviorGuidanceTaskFlow` evaluates events against the active experiment task flow.
4. `BehaviorGuidanceRuleEngine` detects hesitation, repeated ineffective actions, and wrong sequence events.
5. `BehaviorGuidanceLLMClient` converts a structured trigger into short instructional feedback.
6. `BehaviorGuidanceFeedbackManager` displays the feedback inside Unity.
7. `BehaviorGuidanceEvaluationMetrics` writes thesis-facing metrics such as completion time, wrong-sequence counts, intervention counts, and recovery-after-intervention counts.
8. `BehaviorGuidanceStatusOverlay` shows whether the guidance system is preparing, active, paused in standby, not ready, or complete.

## Startup Policy Generation

The thesis-facing transfer mechanism is the startup calibration stage.
At scene start, Unity can send scene metadata, object names, semantic hints, and a lab manual file/path/text to the LLM. The LLM returns a task-policy JSON. The current fallback JSON is used only as an observable Unity-affordance scaffold, not as the core research assumption.

For thesis runs, `BehaviorGuidanceSystem.Require Startup Policy For Monitoring` should remain enabled. In that mode, Unity keeps runtime monitoring paused unless an LLM-generated startup policy is successfully applied. The fallback JSON is then a debugging and baseline scaffold rather than the source of the final guidance logic.

Generated policy files are saved under Unity's persistent data path with the prefix `behavior_guidance_policy_`.
The policy-generation context can also be saved with the prefix `behavior_guidance_policy_context_`, which is useful for experiments and thesis evidence.

## Scene-Specific Fallback Task Flow

If startup policy generation is disabled or fails, the task flow is selected automatically by the current Unity scene:

- `Static_Magnetic_Field` -> `Assets/StreamingAssets/behavior_task_flow_static_magnetic.json`
- `Static_Electric_Field` -> `Assets/StreamingAssets/behavior_task_flow_static_electric.json`
- `Wave_Polarization` -> `Assets/StreamingAssets/behavior_task_flow_wave_polarization.json`

To add another experiment, copy `Assets/StreamingAssets/behavior_task_flow_template.json`, rename it, and update the scene name, experiment id, steps, actor/target object names, and action types. Use actor/target fields for `trigger_enter` steps such as `Solenoid -> Chargebox` or `Polarizer -> WavePath`.

## Test Hotkeys

Debug hotkeys require `Ctrl+Shift` so they do not conflict with normal VR keyboard movement:

- `Ctrl+Shift+P`: manual progress event
- `Ctrl+Shift+H`: manual hesitation trigger
- `Ctrl+Shift+R`: repeated ineffective action test
- `Ctrl+Shift+I`: invalid action test
- `Ctrl+Shift+S`: wrong sequence test
- `Ctrl+Shift+L`: on-demand help test
- `Ctrl+Shift+T`: write a session summary snapshot
- `F8`: toggle guidance standby/resume

## LLM Mode

The module supports two feedback modes:

- Mock/local mode: no API key required, useful for offline demos.
- Real API mode: enable `Use LLM` in `BehaviorGuidanceLLMClient` and provide an API key through the Inspector or `OPENAI_API_KEY`.

If the API key is missing or the request fails, the module falls back to local feedback instead of stopping the experiment.

Automatic feedback is triggered by behavior indicators such as hesitation, repeated ineffective actions, and wrong-sequence actions. `Ctrl+Shift+L` is only a prototype shortcut for learner-requested help. LLM feedback requests are throttled: automatic triggers use a cooldown, on-demand help has a separate cooldown, and a new request is skipped while a previous response is still being generated. Each LLM prompt includes the active task goal, required object/action hints, and the most recent captured events.

Each feedback record is logged with its source. For a real OpenAI response, the readable log tail will show `FEEDBACK ... source=llm_real`.

## Screenshot Context

`BehaviorGuidanceLLMClient` can attach one low-detail Game view screenshot when an LLM feedback request is triggered. This is disabled only by unchecking `Include Game View Screenshot` in the Inspector. The screenshot is treated as secondary visual context; Unity's structured task state remains the source of truth for step and object judgment.
