using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using ChargedObjects;

public class ChargingBox : MonoBehaviour
{
    public int sign = 1;
    private float timer = 0f;

    void OnTriggerStay(Collider collider)
    {
        timer += Time.deltaTime;

        if (timer >= 1f)
        {
            GameObject thisobject = collider.gameObject;
            ChargedObjects.Wire wire = thisobject.GetComponent<ChargedObjects.Wire>();
            if (wire != null)
            {
                if ((wire.electric_mag < 5) && (sign > 0))
                {
                    wire.electric_mag += sign;
                    colorChange(thisobject, wire.electric_mag);
                }
                else if ((wire.electric_mag > -5) && (sign < 0))
                {
                    wire.electric_mag += sign;
                    colorChange(thisobject,wire.electric_mag);
                }
            }


            ChargedObjects.Plane plane = thisobject.GetComponent<ChargedObjects.Plane>();
            if (plane != null)
            {
                if ((plane.electric_mag < 5) && (sign > 0))
                {
                    plane.electric_mag += sign;
                    colorChange(thisobject, plane.electric_mag);
                }
                else if ((plane.electric_mag > -5) && (sign < 0))
                {
                    plane.electric_mag += sign;
                    colorChange(thisobject, plane.electric_mag);
                }
            }

            ChargedObjects.Sphere sphere = thisobject.GetComponent<ChargedObjects.Sphere>();
            if (sphere != null)
            {
                if ((sphere.electric_mag < 5) && (sign > 0))
                {
                    sphere.electric_mag += sign;
                    colorChange(thisobject, sphere.electric_mag);
                }
                else if ((sphere.electric_mag > -5) && (sign < 0))
                {
                    sphere.electric_mag += sign;
                    colorChange(thisobject, sphere.electric_mag);
                }
            }

            ChargedObjects.Solenoid solenoid = thisobject.GetComponent<ChargedObjects.Solenoid>();
            if (solenoid != null)
            {
                if ((solenoid.electric_mag < 5) && (sign > 0))
                {
                    solenoid.electric_mag += sign;
                    colorChange(thisobject, solenoid.electric_mag);
                }
                else if ((solenoid.electric_mag > -5) && (sign < 0))
                {
                    solenoid.electric_mag += sign;
                    colorChange(thisobject, solenoid.electric_mag);
                }
            }

            timer = 0f; // 重置计时器
        }
    }
    void colorChange(GameObject wire, float current_mag)
    {
        var wireRenderer = wire.GetComponent<Renderer>();
        print(current_mag);
        switch (current_mag)
        {
            case 0:
                wireRenderer.material.SetColor("_Color", new Color(1f, 1f, 1f));
                break;
            //light sky blue   
            case 1:
                wireRenderer.material.SetColor("_Color", new Color(135f / 255f, 206f / 255f, 250f / 255f, 0.6f)); 
                break;
            //deep sky blue
            case 2:
                wireRenderer.material.SetColor("_Color", new Color(0f / 255f, 191f / 255f, 255f / 255f, 0.6f));
                break;
            //dodger blue
            case 3:
                wireRenderer.material.SetColor("_Color", new Color(30f / 255f, 144f / 255f, 255f / 255f, 0.6f));
                break;
            //blue
            case 4:
                wireRenderer.material.SetColor("_Color", new Color(0f / 255f, 0f / 255f, 255f / 255f, 0.6f));
                break;
            //navy blue 
            case 5:
                wireRenderer.material.SetColor("_Color", new Color(0f / 255f, 0f / 255f, 128f / 255f, 0.6f));
                break;
            //light sky blue   
            case -1:
                wireRenderer.material.SetColor("_Color", new Color(252f / 255f, 107f / 255f, 3f / 255f, 0.6f));
                break;
            //deep sky blue
            case -2:
                wireRenderer.material.SetColor("_Color", new Color(252f / 255f, 86f / 255f, 3f / 255f, 0.6f));
                break;
            //dodger blue
            case -3:
                wireRenderer.material.SetColor("_Color", new Color(252f / 255f, 65f / 255f, 3f / 255f, 0.6f));
                break;
            //blue
            case -4:
                wireRenderer.material.SetColor("_Color", new Color(252f / 255f, 40f / 255f, 3f / 255f, 0.6f));
                break;
            //navy blue 
            case -5:
                wireRenderer.material.SetColor("_Color", new Color(252f / 255f, 3f / 255f, 3f / 255f, 0.6f));
                break;
        }
    }
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
    }
}
