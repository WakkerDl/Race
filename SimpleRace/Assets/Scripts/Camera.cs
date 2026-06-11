using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Camera : MonoBehaviour
{
    public float moveSmoothness;
    public float rotSmoothness;

    public Vector3 moveOffset;
    public Vector3 rotOffset;

    public Transform carTarget;

    void FixedUpdate()
    {
        FollowTarget();
    }

    void FollowTarget()
    {
        HandlMovement();
        HadleRotation();
    }

    void HandlMovement()
    {
        Vector3 targetPose = new Vector3();
        targetPose = carTarget.TransformPoint(moveOffset);

        transform.position = Vector3.Lerp(transform.position, targetPose, moveSmoothness * Time.deltaTime);
    }

    void HadleRotation()
    {
        var direction = carTarget.position - transform.position;
        var rotation = new Quaternion();

        rotation = Quaternion.LookRotation(direction + rotOffset, Vector3.up);

        transform.rotation = Quaternion.Lerp(transform.rotation, rotation, rotSmoothness * Time.deltaTime);
    }
}
