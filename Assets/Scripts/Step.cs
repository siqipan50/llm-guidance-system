using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class Step : MonoBehaviour
{
    public Button previousButton;
    public Button nextButton;
    public Text text;

    private int currentStep = 0;
    private readonly string[] stepTexts = {
        "Welcome to the experiment!You can click the previous and next buttons to navigate through the steps.",
        "Instructions:\nThis is an experiment about Static Electric Field.",
        "Step1:\nPick up an object and touch the electric field, then put it in the magnetic field, see what happens.",
        "Step2:\nNow change another object and do step1 again, and see what happens now.",
        "Step4:\nOK, you have seen some examples that how these objects interacted with each other. Here are some missions for you."
    };

    private bool canClick = true;

    void Start()
    {
        previousButton.onClick.AddListener(OnPreviousButtonClicked);
        nextButton.onClick.AddListener(OnNextButtonClicked);
        UpdateText();
    }

    public void OnPreviousButtonClicked()
    {
        if (canClick && currentStep > 0)
        {
            currentStep--;
            UpdateText();
            StartCoroutine(Cooldown());
        }
    }

    public void OnNextButtonClicked()
    {
        if (canClick && currentStep < stepTexts.Length - 1)
        {
            currentStep++;
            UpdateText();
            StartCoroutine(Cooldown());
        }
    }

    private IEnumerator Cooldown()
    {
        canClick = false;
        yield return new WaitForSeconds(1f);
        canClick = true;
    }

    private void UpdateText()
    {
        if (currentStep >= 0 && currentStep < stepTexts.Length)
        {
            text.text = stepTexts[currentStep];
        }
        else
        {
            Debug.LogWarning("Step index out of bounds: " + currentStep);
        }
    }
}



