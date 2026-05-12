# LLM Guidance System Standalone Branch

This branch contains only the transferable Behavior Guidance module for the Unity VR laboratory project.

## Contents

- `Assets/Scripts/BehaviorGuidance`: runtime guidance system, event logging, actor-target task flow, rule detection, LLM client, feedback UI, status overlay, metrics, and documentation.
- `Assets/Editor/BehaviorGuidanceInstaller.cs`: Unity Editor menu installer and portable package exporter.
- `Assets/StreamingAssets/behavior_task_flow_*.json`: fallback task-flow scaffolds for the existing magnetic, electric, and wave-polarization experiments.
- `BehaviorGuidancePortable.unitypackage`: importable Unity package containing the module.

## Privacy

This branch intentionally does not include personal OpenAI API keys, personal lab manual paths, runtime logs, generated policies, or lab manual PDFs.

Configure API and lab manual values locally after import. Prefer using the `OPENAI_API_KEY` environment variable instead of saving a key in a Unity scene.

## Basic Import Workflow

1. Import `BehaviorGuidancePortable.unitypackage` into a Unity project.
2. Open a target experiment scene.
3. Run `Tools > Behavior Guidance > Install In Current Scene`.
4. Run `Tools > Behavior Guidance > Add Probes To Scene Objects`.
5. Configure `GuidanceSystem > BehaviorGuidanceLLMClient` locally.
6. Press Play and wait for the status overlay to show `Guidance Active`.

See `Assets/Scripts/BehaviorGuidance/BehaviorGuidanceInstallation.md` and `BehaviorGuidanceTransferChecklist.md` for detailed setup and evaluation instructions.
