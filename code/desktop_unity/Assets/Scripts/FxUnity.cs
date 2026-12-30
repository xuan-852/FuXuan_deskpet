using System;
using UnityEngine;

// All implementations live in the same trusted, compiled Player assembly.
// Downstream code continues to consume the contract, never an implementation ID.
public static class FxUnity
{
    public static FxPort<T> Port<T>() where T : Component => new FxPort<T>("unity/" + typeof(T).Name);

    public static FxUnit Replace<T, TNew>(string id, Action<FxInputs,TNew> setup = null,
        params FxPort[] inputs) where T : Component where TNew : T =>
        ProductComposition.Slot<T>().Create(id,typeof(TNew),
            setup == null ? null : (Action<FxInputs,T>)((i,c) => setup(i,(TNew)c)),inputs);

    public static FxUnit Add<T>(string id, FxDomain phase, Action<FxInputs,T> setup = null,
        params FxPort[] inputs) where T : MonoBehaviour
    {
        if (ProductComposition.Known(typeof(T)))
            throw new InvalidOperationException("Use Replace for an existing Unity contract");
        return new Slot<T>(phase,false,null,setup,inputs,null).Create(id,typeof(T),null,Array.Empty<FxPort>());
    }

    internal interface ISlot
    {
        FxPort Port { get; }
        FxDomain Phase { get; }
        FxUnit Default();
    }

    internal sealed class Slot<T> : ISlot where T : Component
    {
        readonly bool child;
        readonly Func<FxInputs,T> current;
        readonly Action<FxInputs,T> bind;
        readonly FxPort[] inputs;
        readonly Action before;
        readonly FxPort<T> port = FxUnity.Port<T>();
        public FxPort Port => port;
        public FxDomain Phase { get; }

        internal Slot(FxDomain phase,bool child,Func<FxInputs,T> current,Action<FxInputs,T> bind,FxPort[] inputs,Action before)
        {
            if (phase > FxDomain.Services) throw new ArgumentException("Invalid Unity mount clock");
            Phase=phase;
            this.child=child;
            this.current=current;
            this.bind=bind;
            this.inputs=inputs ?? Array.Empty<FxPort>();
            this.before=before;
        }

        public FxUnit Default() => Create(typeof(T).Name,typeof(T),null,Array.Empty<FxPort>());

        internal FxUnit Create(string id,Type implementation,Action<FxInputs,T> setup,FxPort[] extra)
        {
            if (implementation.IsAbstract || !typeof(T).IsAssignableFrom(implementation))
                throw new ArgumentException("Invalid Unity implementation for " + typeof(T).Name);
            var dependencies = new FxPort[inputs.Length + extra.Length];
            inputs.CopyTo(dependencies,0);
            extra.CopyTo(dependencies,inputs.Length);
            return FxUnit.Ingress(id,Phase,port,context =>
            {
                before?.Invoke();
                var host=context.Source<GameObject>();
                T existing=current == null ? null : current(context);
                var result=Install(host,implementation,child,existing);
                bind?.Invoke(context,result);
                setup?.Invoke(context,result);
                return result;
            },dependencies).WithBoundary(port,implementation);
        }
    }

    internal static T Install<T>(GameObject host, Type implementation, bool child, T current=null) where T : Component
    {
        if (current == null) current = child ? host.GetComponentInChildren<T>(true) : host.GetComponent<T>();
        if (current != null)
        {
            if (current.GetType() != implementation)
                throw new InvalidOperationException("Already installed " + current.GetType().Name +
                    " conflicts with " + implementation.Name);
            return current;
        }
        var target = child ? new GameObject(typeof(T).Name) : host;
        if (child && !host.activeInHierarchy) target.SetActive(false);
        var component = (T)target.AddComponent(implementation);
        if (component == null) throw new InvalidOperationException("Could not install " + implementation.Name);
        if (child)
        {
            target.transform.SetParent(host.transform);
            target.SetActive(true);
        }
        return component;
    }
}
