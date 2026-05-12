using System;
using UnityEngine;

namespace BehaviorGuidance
{
    [Serializable]
    public class BehaviorGuidanceEvent
    {
        public string timestamp;
        public float timeSinceStartup;
        public string sceneName;
        public string stepId;
        public string objectName;
        public string actorObjectName;
        public string targetObjectName;
        public string actionType;
        public string result;
        public string detail;
        public Vector3 position;

        public static BehaviorGuidanceEvent Create(
            string sceneName,
            string stepId,
            string objectName,
            string actionType,
            string result,
            string detail,
            Vector3 position)
        {
            return Create(
                sceneName,
                stepId,
                objectName,
                "",
                actionType,
                result,
                detail,
                position);
        }

        public static BehaviorGuidanceEvent Create(
            string sceneName,
            string stepId,
            string actorObjectName,
            string targetObjectName,
            string actionType,
            string result,
            string detail,
            Vector3 position)
        {
            return new BehaviorGuidanceEvent
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                timeSinceStartup = Time.realtimeSinceStartup,
                sceneName = sceneName,
                stepId = stepId,
                objectName = actorObjectName,
                actorObjectName = actorObjectName,
                targetObjectName = targetObjectName,
                actionType = actionType,
                result = result,
                detail = detail,
                position = position
            };
        }
    }

    [Serializable]
    public class GuidanceTrigger
    {
        public string timestamp;
        public string sceneName;
        public string stepId;
        public string indicator;
        public string feedbackType;
        public string observedBehavior;
        public string suggestedMessage;

        public static GuidanceTrigger Create(
            string sceneName,
            string stepId,
            string indicator,
            string feedbackType,
            string observedBehavior,
            string suggestedMessage)
        {
            return new GuidanceTrigger
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                sceneName = sceneName,
                stepId = stepId,
                indicator = indicator,
                feedbackType = feedbackType,
                observedBehavior = observedBehavior,
                suggestedMessage = suggestedMessage
            };
        }
    }

    [Serializable]
    public class GuidanceFeedbackRecord
    {
        public string timestamp;
        public float timeSinceStartup;
        public string sceneName;
        public string stepId;
        public string indicator;
        public string feedbackType;
        public string source;
        public string message;
        public bool displayed;
        public string discardReason;

        public static GuidanceFeedbackRecord Create(
            GuidanceTrigger trigger,
            string message,
            string source,
            bool displayed,
            string discardReason)
        {
            return new GuidanceFeedbackRecord
            {
                timestamp = DateTime.UtcNow.ToString("o"),
                timeSinceStartup = Time.realtimeSinceStartup,
                sceneName = trigger == null ? "" : trigger.sceneName,
                stepId = trigger == null ? "" : trigger.stepId,
                indicator = trigger == null ? "" : trigger.indicator,
                feedbackType = trigger == null ? "" : trigger.feedbackType,
                source = source,
                message = message,
                displayed = displayed,
                discardReason = discardReason
            };
        }
    }

    [Serializable]
    public class BehaviorGuidanceSessionSummary
    {
        public string timestamp;
        public string sceneName;
        public string currentStepId;
        public float durationSeconds;
        public int totalEvents;
        public int totalTriggers;
        public CounterItem[] eventResults;
        public CounterItem[] actionTypes;
        public CounterItem[] triggerIndicators;
    }

    [Serializable]
    public class CounterItem
    {
        public string name;
        public int count;
    }
}
