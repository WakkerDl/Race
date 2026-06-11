using UnityEngine;

[System.Serializable]
public class EngineNote
{
    public AudioSource source;
    [Tooltip("Диапазон работы этого семпла")]
    public float minRPM = 0f;
    public float peakRPM = 3000f;
    public float maxRPM = 6000f;

    [Tooltip("Кривая маппинга RPM -> Pitch. X=нормализованный RPM (0..1), Y=питч")]
    public AnimationCurve pitchCurve = AnimationCurve.Linear(0f, 0.5f, 1f, 2f);

    [Tooltip("Базовая громкость этой ноты")]
    public float baseVolume = 1f;

    /// <summary>
    /// Возвращает целевую громкость и устанавливает питч
    /// </summary>
    public float Evaluate(float rpm, float load)
    {
        if (source == null || !source.clip) return 0f;

        // 1. Расчет нормализованного положения в диапазоне этой ноты
        float normalizedRPM = 0f;
        float volumeEnvelope = 0f;

        if (rpm >= minRPM && rpm <= maxRPM)
        {
            if (rpm < peakRPM)
            {
                normalizedRPM = Mathf.InverseLerp(minRPM, peakRPM, rpm) * 0.5f;
                volumeEnvelope = Mathf.InverseLerp(minRPM, peakRPM, rpm);
            }
            else
            {
                normalizedRPM = 0.5f + Mathf.InverseLerp(peakRPM, maxRPM, rpm) * 0.5f;
                volumeEnvelope = Mathf.InverseLerp(maxRPM, peakRPM, rpm);
            }
        }

        // 2. Питч по кривой (логарифмическое восприятие)
        source.pitch = Mathf.Max(0.01f, pitchCurve.Evaluate(normalizedRPM));

        // 3. Модуляция громкости нагрузкой
        // Под нагрузкой звук становится "плотнее" и громче
        float loadFactor = Mathf.Lerp(0.6f, 1.2f, load);

        return volumeEnvelope * baseVolume * loadFactor;
    }
}

public class MyEngineAudio : MonoBehaviour
{
    public EngineNote[] engineNotes = new EngineNote[4];
    public CarControl carControl;

    [Header("Настройки микширования")]
    public float masterVolume = 1f;
    [Tooltip("Скорость сглаживания громкости (избегает треска)")]
    public float volumeSmoothing = 10f;
    [Tooltip("Скорость сглаживания питча")]
    public float pitchSmoothing = 15f;

    private float[] currentVolumes;
    private float[] targetVolumes;

    void Start()
    {
        currentVolumes = new float[engineNotes.Length];
        targetVolumes = new float[engineNotes.Length];

        // Инициализация питчей без щелчков
        foreach (var note in engineNotes)
            if (note.source) note.source.pitch = 0.01f;
    }

    void Update()
    {
        if (!carControl) return;

        float rpm = carControl.currentRPM;
        float load = carControl.engineLoad;
        float totalTargetVolume = 0f;

        // 1. Вычисляем целевые значения
        for (int i = 0; i < engineNotes.Length; i++)
        {
            targetVolumes[i] = engineNotes[i].Evaluate(rpm, load);
            totalTargetVolume += targetVolumes[i];
        }

        // 2. Нормализация и сглаживание (предотвращает клиппинг и треск)
        for (int i = 0; i < engineNotes.Length; i++)
        {
            float normalizedTarget = totalTargetVolume > 0f
                ? targetVolumes[i] / totalTargetVolume
                : 0f;

            // Плавная интерполяция громкости
            currentVolumes[i] = Mathf.Lerp(currentVolumes[i], normalizedTarget, Time.deltaTime * volumeSmoothing);

            // Применяем мастер-громкость
            float finalVol = currentVolumes[i] * masterVolume;
            engineNotes[i].source.volume = finalVol;
            engineNotes[i].source.mute = finalVol < 0.001f;
        }
    }
}