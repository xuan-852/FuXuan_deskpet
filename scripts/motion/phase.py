"""Pick a foot phase from the graph's own moving goals."""
import runtime as rt


class Walk:
    def __init__(self, generated):
        np = rt.np
        self.p, self.r = generated
        self.offsets = np.arange(60,195)
        self.ids = [24,25,28,29]
        self.rel = (self.p[:,self.ids]-self.p[:,0:1])*[1.,0.,1.]
        self.vel = (self.rel[3:]-self.rel[:-3])*10
        self.phase = self.p[:,24,2]-self.p[:,28,2]

    def match(self, history):
        np = rt.np
        from library47 import turn
        last = history[-1]
        local = (history[:,self.ids]-history[:,0:1]) @ turn(-float(rt.heading(last))).T
        p = local[-1]*[1.,0.,1.]
        v = (local[-1]-local[-4])*[10.,0.,10.]
        s = self.offsets
        err = ((self.rel[s]-p)**2 + .008*(self.vel[s-3]-v)**2).sum((1,2))
        return int(s[err.argmin()])

    def goal(self, history, root, angle, speed, steps, mode):
        np = rt.np
        from library47 import turn
        k = self.match(history)
        end = k + steps
        if mode == "cross":
            window = np.arange(end-8,end+9)
            end = int(window[np.argmin(abs(self.phase[window]))])
        drift = self.p[end,0,0] - self.p[k,0,0]
        horizon = steps / 30.
        distance = speed * horizon
        if mode == "cross":
            # A constant-speed horizon starts too far away after a quiet hold.
            # Integrate the missing distance while weight shifts onto one leg.
            # Only the future destination changes, never the output or its clock.
            initial = np.linalg.norm((history[-1,0]-history[-4,0])*[1.,0.,1.])*10.
            distance -= .5 * min(horizon, .9) * max(0., speed-initial)
        point = root + turn(angle) @ np.array([drift,0.,distance])
        sample = slice(end,end+4)
        v = None if mode == "natural" else speed
        return rt.place(self.p[sample],self.r[sample],point,angle,velocity=v)
