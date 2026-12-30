using UnityEngine;

// Offsets from the unmodified walk/idle source. Pressure comes from the
// previous visible pose. There is no stimulus category, cue age or phase.
public struct H37Gaze
{
    public Vector2 Head, Trunk;
    Vector2 headSpeed, trunkSpeed;
    public float EyeLoad { get; private set; }
    public float NeckLoad { get; private set; }

    public static Vector2 Difference(Vector2 from, Vector2 to) =>
        new Vector2(Mathf.DeltaAngle(from.x,to.x), to.y-from.y);

    public static float Quality(float angle) =>
        angle >= 0 ? 1f-Mathf.InverseLerp(3f,34f,angle) : 0f;

    public void Read(Vector2 eye, Vector2 neck, float dt)
    {
        if (!(dt>0 && dt<=.12f)) return;
        // Integrate cost of sustaining eccentric rotations. Effort recedes
        // when the heavier joints have caught up, even during a long look.
        float ocular = new Vector2(eye.x/10f,eye.y/7f).sqrMagnitude;
        float cervical = new Vector2(neck.x/24f,neck.y/18f).sqrMagnitude;
        EyeLoad = Mathf.Lerp(EyeLoad,Mathf.Clamp01(ocular),1-Mathf.Exp(-3.3f*dt));
        NeckLoad = Mathf.Lerp(NeckLoad,Mathf.Clamp01(cervical),1-Mathf.Exp(-2.5f*dt));
    }

    static float Share(float gap, float radius, float load)
    {
        float free = radius * (1f-.93f*load);
        // A light shift within the current comfortable field needs little
        // effort. The same angle under sustained load recruits more support.
        return gap - Mathf.Clamp(gap,-free,free) * (.94f-.49f*load);
    }

    static void Move(ref Vector2 offset, ref Vector2 velocity, Vector2 torque, float stiffness,
        float maxAcceleration, float maxSpeed, float dt)
    {
        float drag = 2f*Mathf.Sqrt(stiffness);
        Vector2 a = (torque * stiffness - velocity * drag)/(1 + drag*dt + stiffness*dt*dt);
        velocity = Vector2.ClampMagnitude(velocity + Vector2.ClampMagnitude(a,maxAcceleration)*dt,maxSpeed);
        offset += velocity*dt;
    }

    static float Limit(float value, ref float rate, float low, float high)
    {
        if ((value>high && rate>0) || (value<low && rate<0)) rate=0;
        return Mathf.Clamp(value,low,high);
    }

    public void Advance(Vector2 aim, Vector2 seenHead, Vector2 seenChest, float travel,
        bool visible, bool reliable, float dt)
    {
        if (!reliable || !(dt>0 && dt<=.12f))
        {
            this=default;
            return;
        }
        Vector2 gap=Difference(seenHead,aim);
        Vector2 neck=Difference(seenChest,seenHead);
        // Optical miss + measured eye eccentricity = current demand on the
        // neck. It is the loaded neck, not a delayed copy of the cue, that
        // recruits the trunk. The trunk pays more for rotating in stride.
        Vector2 headTorque = visible ? new Vector2(
            Share(gap.x,8f,EyeLoad),Share(gap.y,5.4f,EyeLoad)) - .073f*Head : -Head;
        Vector2 trunkTorque = visible ? new Vector2(
            Share(neck.x,8f,NeckLoad),.67f*Share(neck.y,8f,NeckLoad))
            - (1.12f+Mathf.Clamp01(travel))*Trunk : -Trunk;
        Move(ref Head,ref headSpeed,headTorque,145f,1190f,148f,dt);
        Move(ref Trunk,ref trunkSpeed,trunkTorque,34f,310f,71f,dt);
        Head.x=Limit(Head.x,ref headSpeed.x,-43,43);
        Head.y=Limit(Head.y,ref headSpeed.y,-23,36);
        Trunk.x=Limit(Trunk.x,ref trunkSpeed.x,-20,20);
        Trunk.y=Limit(Trunk.y,ref trunkSpeed.y,-5,12);
    }

    public static Vector2 Eyes(Vector2 measured, Vector2 residual, float dt)
    {
        Vector2 demand = new Vector2(Mathf.Clamp(residual.x,-10.9f,10.9f),
            Mathf.Clamp(residual.y,-7.4f,7.4f));
        // Bounded ocular velocity. The same current target immediately
        // counter-rotates the eyes as neck or torso catches up.
        return Vector2.MoveTowards(measured,demand,285f*dt);
    }
}
