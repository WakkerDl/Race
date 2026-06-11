using System.Collections.Generic;
using UnityEngine;

public class CarControl : MonoBehaviour
{
    public enum Axel { Front, Rear }

    [System.Serializable]
    public struct Wheel
    {
        public GameObject wheelModel;
        public WheelCollider wheelCollider;
        public Axel axel;
    }

    public float idleRPM = 800f;
    public float maxRPM = 8000f;

    [HideInInspector] public float engineLoad;

    [Header("Коробка передач")]
    public float[] gearRatios = { 3.5f, 2.0f, 1.3f, 1.0f, 0.8f }; // 5 ступеней
    public float finalDrive = 3.5f;
    private int currentGear = 0; // 0 = первая
    private bool isNeutral = false;

    [Header("Ручная КПП")]
    public KeyCode upshiftKey = KeyCode.E;
    public KeyCode downshiftKey = KeyCode.Q;
    public float shiftDelay = 0.3f; // Время блокировки после переключения (сек)

    [Header("Управление")]
    public float maxSteeringAngle = 35f;
    public float turnSensitivity = 1.0f;
    public float brakeTorque = 10f;

    [Header("Центр масс")]
    public GameObject centerOfMassOffset;

    public List<Wheel> wheels;

    private float moveInput;
    private float steeringInput;
    private Rigidbody carRb;
    public float currentRPM;

    public AnimationCurve engineTorqueCurve;

    void Start()
    {
        carRb = GetComponent<Rigidbody>();

        if (centerOfMassOffset == null)
        {
            // Создаем временный низкий центр масс
            carRb.centerOfMass = new Vector3(0, -0.5f, 0); // Ниже центра автомобиля
        }
        else
        {
            carRb.centerOfMass = centerOfMassOffset.transform.localPosition;
        }

        engineTorqueCurve = new AnimationCurve(
            new Keyframe(800f, 280f),
            new Keyframe(2800f, 330f),
            new Keyframe(4800f, 360f),
            new Keyframe(6500f, 340f),
            new Keyframe(7500f, 320f)
        );
    }

    void Update()
    {
        GetInput();
        AnimateWheels();
        UpdateEngineRPMFromWheels();
        HandleManualShifting();
        CalculateEngineLoad();
    }

    void FixedUpdate()
    {
        ApplyMotorTorque();
        ApplySteering();
        ApplyBraking();
    }

    void GetInput()
    {
        moveInput = Input.GetAxis("Vertical");
        steeringInput = Input.GetAxis("Horizontal");
    }

    void CalculateEngineLoad()
    {
        // Нагрузка = отношение текущего момента к максимально возможному при этих оборотах
        float maxTorqueAtRPM = engineTorqueCurve.Evaluate(currentRPM);
        float currentTorque = maxTorqueAtRPM * Mathf.Max(0f, moveInput);

        // Нормализуем + учитываем инерцию (упрощенно через дроссель)
        // Если газ в пол, а обороты растут медленно -> нагрузка высокая
        engineLoad = Mathf.Clamp01(currentTorque / Mathf.Max(maxTorqueAtRPM, 1f));
    }


    // ★ Главное: обороты двигателя вычисляются из реальной скорости вращения ведущих колёс
    void UpdateEngineRPMFromWheels()
    {

        if (isNeutral)
        {
            float throttle = Mathf.Max(0f, moveInput);
            float targRPM = Mathf.Lerp(idleRPM, maxRPM, throttle);
            currentRPM = Mathf.Lerp(currentRPM, targRPM, Time.deltaTime * 8f);
            currentRPM = Mathf.Clamp(currentRPM, idleRPM, maxRPM);
            return; // Выходим, не считаем от колёс
        }

        float totalWheelRPM = 0f;
        int driveWheelCount = 0;

        foreach (var wheel in wheels)
        {
            // Считаем только ведущие колёса (у тебя в структуре есть axel, но нет isDriveWheel.
            // Для простоты считаем все колёса ведущими. Если хочешь разделить — добавь поле bool isDriveWheel.
            totalWheelRPM += Mathf.Abs(wheel.wheelCollider.rpm);
            driveWheelCount++;
        }

        if (driveWheelCount == 0) return;

        float avgWheelRPM = totalWheelRPM / driveWheelCount;
        // Обороты двигателя = обороты колёс * главная пара * передача
        float targetRPM = avgWheelRPM * finalDrive * gearRatios[currentGear];

        // Плавное сглаживание, чтобы обороты не дёргались
        currentRPM = Mathf.Lerp(currentRPM, targetRPM, Time.deltaTime * 5f);
        currentRPM = Mathf.Clamp(currentRPM, idleRPM, maxRPM);

        // Имитация холостого хода, если машина стоит
        if (Mathf.Abs(avgWheelRPM) < 5f && moveInput < 0.1f && currentRPM < idleRPM)
            currentRPM = idleRPM;
    }

    // Автоматическое переключение передач
    void HandleManualShifting()
    {
        // Повышение (E)
        if (Input.GetKeyDown(KeyCode.E))
        {
            if (isNeutral)
            {
                // С нейтрали включаем 1-ю передачу
                isNeutral = false;
                currentGear = 0;

                // Синхронизируем RPM с колёсами при включении передачи
                SyncRPMWithWheels();
            }
            else if (currentGear < gearRatios.Length - 1)
            {
                // Обычное повышение передачи
                currentGear++;
                ApplyShiftRPMDrop();
            }
        }
        // Понижение (Q)
        else if (Input.GetKeyDown(KeyCode.Q))
        {
            if (currentGear == 0 && !isNeutral)
            {
                // На 1-й передаче Q включает нейтраль
                isNeutral = true;
            }
            else if (!isNeutral && currentGear > 0)
            {
                // Обычное понижение передачи
                currentGear--;
                ApplyShiftRPMDrop();
            }
        }
    }

    // Падение оборотов при переключении (как было в авто-режиме)
    private void ApplyShiftRPMDrop()
    {
        // Определяем направление переключения по изменению gear
        // Для повышения: RPM падают пропорционально отношению передач
        // Для понижения: RPM растут
        float prevRatio = gearRatios[currentGear + (Input.GetKeyDown(KeyCode.E) ? -1 : 1)];
        float currRatio = gearRatios[currentGear];

        if (prevRatio > 0f && currRatio > 0f)
            currentRPM *= currRatio / prevRatio;

        currentRPM = Mathf.Clamp(currentRPM, idleRPM, maxRPM);
    }

    // Синхронизация RPM при выходе из нейтрали
    private void SyncRPMWithWheels()
    {
        float totalWheelRPM = 0f;
        int count = 0;
        foreach (var w in wheels)
        {
            totalWheelRPM += Mathf.Abs(w.wheelCollider.rpm);
            count++;
        }
        if (count > 0)
        {
            float syncRPM = (totalWheelRPM / count) * finalDrive * gearRatios[currentGear];
            currentRPM = Mathf.Clamp(syncRPM, idleRPM, maxRPM);
        }
    }

    // Применение крутящего момента к колёсам с использованием кривой engineTorqueCurve
    void ApplyMotorTorque()
    {
        if (isNeutral)
        {
            foreach (var wheel in wheels)
                wheel.wheelCollider.motorTorque = 0f;
            return;
        }

        // 1. Максимальный момент при текущих оборотах
        float maxTorque = engineTorqueCurve.Evaluate(currentRPM);
        // 2. Умножаем на педаль газа (только положительные значения – езда вперёд)
        float throttle = Mathf.Max(0f, moveInput);
        float engineTorque = maxTorque * throttle;
        // 3. Момент на колёсах с учётом трансмиссии
        float torqueAtWheels = engineTorque * gearRatios[currentGear] * finalDrive;

        // 4. Распределяем момент между всеми колёсами (у тебя все колёса ведущие)
        int wheelsCount = wheels.Count;
        if (wheelsCount == 0) return;
        float torquePerWheel = torqueAtWheels / wheelsCount;

        foreach (var wheel in wheels)
        {
            wheel.wheelCollider.motorTorque = torquePerWheel;
        }
    }

    void ApplySteering()
    {
        foreach (var wheel in wheels)
        {
            if (wheel.axel == Axel.Front)
            {
                float targetSteer = steeringInput * turnSensitivity * maxSteeringAngle;
                wheel.wheelCollider.steerAngle = Mathf.Lerp(wheel.wheelCollider.steerAngle, targetSteer, 0.3f);
            }
        }
    }

    void ApplyBraking()
    {
        if (Input.GetKey(KeyCode.S))
        {
            foreach (var wheel in wheels)
                wheel.wheelCollider.brakeTorque = brakeTorque;
        }
        else
        {
            foreach (var wheel in wheels)
                wheel.wheelCollider.brakeTorque = 0f;
        }
    }

    void AnimateWheels()
    {
        foreach (var wheel in wheels)
        {
            if (wheel.wheelModel != null)
            {
                wheel.wheelCollider.GetWorldPose(out Vector3 pos, out Quaternion rot);
                wheel.wheelModel.transform.position = pos;
                wheel.wheelModel.transform.rotation = rot;
            }
        }
    }
}