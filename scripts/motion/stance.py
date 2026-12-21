"""StayStill lateral response for the SOMA goal, upstream of MotionBricks.

World Y is up. The regression uses metres and global roll radians. Feet stay
at the reference locations. There is no post-render correction or motion tape.
"""
import json
import numpy as np
from features47 import PARENTS
from library47 import place


def unit(v):
    return v / np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-9)


def swing(a,b):
    """Shortest arc between two non-opposite limb directions."""
    a,b = unit(a),unit(b)
    x,y,z = np.cross(a,b).T
    k = np.zeros((len(a),3,3))
    k[:,0,1],k[:,0,2],k[:,1,2] = -z,y,-x
    k -= k.swapaxes(1,2).copy()
    return np.eye(3)+k+(k@k)/(1+(a*b).sum(axis=1)[:,None,None])


def turn(v):
    s,c = np.sin(v),np.cos(v)
    m = np.zeros((len(v),3,3))
    m[:,0,0] = m[:,1,1] = c
    m[:,0,1],m[:,1,0],m[:,2,2] = -s,s,1
    return m


def mul(r,x):
    return (r @ x[...,None])[...,0]


class Stance:
    def __init__(self,path):
        data = json.loads(path.read_text(encoding="ascii"))
        if (data.get("version")!=1 or data.get("source")!="5e07aef93361ea61edcfef66abf82006"
                or data.get("actors")!=35 or data.get("trainFrames")!=80783):
            raise ValueError("StayStill calibration mismatch")
        self.coef = np.array(data["roll"],dtype=float)
        if self.coef.shape!=(8,) or not np.all(np.abs(self.coef)<2):
            raise ValueError("StayStill gain")

    def goal(self, neutral, lean, point, angle):
        p,r = self.offset(*neutral,lean)
        # place() subtracts the new pelvis location. Restore the shift so that
        # both planted ankles have exactly the same world goals as at zero lean.
        from library47 import turn as yaw
        offset = yaw(angle) @ (p[0,0]-neutral[0][0,0])
        return place(p,r,point+offset,angle)

    def offset(self, src, rot, lean):
        if not -.43<=lean<=.43:
            raise ValueError("StayStill offset")
        if lean == 0:
            return src,rot
        dx = .5*(src[:,24,0]-src[:,28,0])*lean
        hip,spine,shoulders = [turn(k*dx) for k in self.coef[:3]]
        p,r = src.copy(),rot.copy()
        p[:,0,0] += dx
        # Absolute segment responses, not additive local rolls on every spine.
        # Head and arm roll have little predictive power on held-out actors.
        for j,m in ((0,hip),(1,spine),(2,spine),(3,shoulders),(10,shoulders),(16,shoulders)):
            r[:,j] = m @ rot[:,j]
        for j,k in enumerate(PARENTS[1:],1):
            if j<22 or j in (22,26):
                p[:,j] = p[:,k]+mul(r[:,k]@rot[:,k].swapaxes(1,2),src[:,j]-src[:,k])
        # Solve both chain lengths together. Lower the pelvis only by the
        # minimum amount needed when one leg would exceed its reach.
        lower = np.zeros(len(p))
        for j in (22,26):
            a,b = j+1,j+2
            reach = (np.linalg.norm(src[:,a]-src[:,j],axis=1)+
                     np.linalg.norm(src[:,b]-src[:,a],axis=1))
            v = p[:,j]-p[:,b]
            h = np.sqrt(np.maximum(reach**2-v[:,0]**2-v[:,2]**2,0))
            lower = np.maximum(lower,v[:,1]-h)
        p[:,list(range(23))+[26],1] -= lower[:,None]
        for j in (22,26):
            a,b = j+1,j+2
            thigh,shin = src[:,a]-src[:,j],src[:,b]-src[:,a]
            v = p[:,b]-p[:,j]
            n = unit(v)
            d = np.linalg.norm(v,axis=1)
            u2 = (thigh*thigh).sum(axis=1)
            along = (u2-(shin*shin).sum(axis=1)+d*d)/(2*d)
            old = unit(thigh+shin)
            bend = unit(thigh-old*(thigh*old).sum(axis=1,keepdims=True))
            plane = mul(swing(old,n),bend)
            p[:,a] = p[:,j]+n*along[:,None]+plane*np.sqrt(np.maximum(u2-along**2,0))[:,None]
            r[:,j] = swing(thigh,p[:,a]-p[:,j])@rot[:,j]
            r[:,a] = swing(shin,p[:,b]-p[:,a])@rot[:,a]
        return p,r
