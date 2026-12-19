namespace Universe.Core;

/// <summary>An immutable frame in a right-handed hierarchy.</summary>
public sealed class ReferenceFrame
{
    private readonly ReferenceFrame? _parent;
    private readonly ReferenceFrame _root;
    private readonly int _depth;
    private readonly Vector3d _originInParentMetres;
    private readonly Rotation3d _rotationToParent;

    public ReferenceFrame()
    {
        _root = this;
        _rotationToParent = Rotation3d.Identity;
    }

    public ReferenceFrame(ReferenceFrame parent, Vector3d originInParentMetres, Rotation3d? rotationToParent = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _parent = parent;
        _root = parent._root;
        _depth = checked(parent._depth + 1);
        _originInParentMetres = originInParentMetres;
        _rotationToParent = rotationToParent ?? Rotation3d.Identity;
    }

    /// <summary>Returns the offset from the observer to the point, expressed in the observer frame.</summary>
    public Vector3d RelativePosition(Vector3d pointMetres, ReferenceFrame observer, Vector3d observerMetres)
    {
        ArgumentNullException.ThrowIfNull(observer);
        if (_root != observer._root)
            throw new ArgumentException("Frames must share a root.", nameof(observer));

        var source = this;
        var target = observer;
        while (source._depth > target._depth)
        {
            if (source._parent == target)
                return IntoObserverBasis((source._originInParentMetres - observerMetres)
                    + source._rotationToParent.Apply(pointMetres), target, observer);

            pointMetres = source.ToParent(pointMetres);
            source = source._parent!;
        }

        while (target._depth > source._depth)
        {
            if (target._parent == source)
                return IntoObserverBasis((pointMetres - target._originInParentMetres)
                    - target._rotationToParent.Apply(observerMetres), source, observer);

            observerMetres = target.ToParent(observerMetres);
            target = target._parent!;
        }

        while (source != target)
        {
            // Subtract the sibling origins before adding local offsets in their common parent.
            if (source._parent == target._parent)
            {
                Vector3d displacement = (source._originInParentMetres - target._originInParentMetres)
                    + (source._rotationToParent.Apply(pointMetres) - target._rotationToParent.Apply(observerMetres));
                return IntoObserverBasis(displacement, source._parent!, observer);
            }

            pointMetres = source.ToParent(pointMetres);
            observerMetres = target.ToParent(observerMetres);
            source = source._parent!;
            target = target._parent!;
        }

        return IntoObserverBasis(pointMetres - observerMetres, source, observer);
    }

    private Vector3d ToParent(Vector3d pointMetres) =>
        _originInParentMetres + _rotationToParent.Apply(pointMetres);

    private static Vector3d IntoObserverBasis(Vector3d offset, ReferenceFrame ancestor, ReferenceFrame observer)
    {
        Rotation3d rotation = Rotation3d.Identity;
        for (ReferenceFrame frame = observer; frame != ancestor; frame = frame._parent!)
            rotation = frame._rotationToParent.Compose(rotation);

        return rotation.ApplyInverse(offset);
    }
}
