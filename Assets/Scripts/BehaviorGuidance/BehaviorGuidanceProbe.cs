using UnityEngine;

namespace BehaviorGuidance
{
    public class BehaviorGuidanceProbe : MonoBehaviour
    {
        public string actionType = "object_interaction";
        public string result = "no_progress";
        public string detail = "Object interaction detected.";
        public float movementLogDistance = 0.15f;
        public float movementLogIntervalSeconds = 1.0f;
        public bool includeHierarchyInEventObjectName = true;

        private Vector3 lastLoggedPosition;
        private float lastMovementLogTime;

        private void Start()
        {
            lastLoggedPosition = transform.position;
        }

        private void Update()
        {
            if (Vector3.Distance(transform.position, lastLoggedPosition) < movementLogDistance)
            {
                return;
            }

            if (Time.realtimeSinceStartup - lastMovementLogTime < movementLogIntervalSeconds)
            {
                return;
            }

            lastLoggedPosition = transform.position;
            lastMovementLogTime = Time.realtimeSinceStartup;
            Log("transform_moved", "no_progress", "Object moved by more than " + movementLogDistance.ToString("0.00") + " meters.");
        }

        private void OnMouseDown()
        {
            Log("mouse_down", result, detail);
        }

        private void OnTriggerEnter(Collider other)
        {
            var targetName = other == null || other.gameObject == null ? "" : EventObjectName(other.gameObject);
            Log("trigger_enter", "no_progress", "Triggered by " + targetName, targetName);
        }

        public void LogProgress()
        {
            Log(actionType, "progress", "Progress manually reported by probe.");
        }

        public void LogInvalid()
        {
            Log(actionType, "invalid", "Invalid action manually reported by probe.");
        }

        private void Log(string actualAction, string actualResult, string actualDetail)
        {
            Log(actualAction, actualResult, actualDetail, "");
        }

        private void Log(string actualAction, string actualResult, string actualDetail, string targetObjectName)
        {
            if (BehaviorGuidanceLogger.Instance == null)
            {
                return;
            }

            BehaviorGuidanceLogger.Instance.LogEvent(EventObjectName(gameObject), targetObjectName, actualAction, actualResult, actualDetail, transform.position);
        }

        private string EventObjectName(GameObject go)
        {
            if (go == null)
            {
                return "";
            }

            if (!includeHierarchyInEventObjectName)
            {
                return go.name;
            }

            var path = HierarchyPath(go.transform);
            return string.IsNullOrEmpty(path) ? go.name : path;
        }

        private string HierarchyPath(Transform item)
        {
            if (item == null)
            {
                return "";
            }

            var names = new System.Collections.Generic.List<string>();
            var current = item;
            while (current != null)
            {
                names.Insert(0, current.name);
                current = current.parent;
            }

            return string.Join("/", names.ToArray());
        }
    }
}
