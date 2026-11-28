using ACadSharp.Entities;

namespace ACadSharp.IO.Templates;

internal class CadMeshTemplate : CadEntityTemplate<Mesh>
{
	public CadMeshTemplate() { }

	public CadMeshTemplate(Mesh mesh) : base(mesh) { }

	/// <summary>
	/// Gets or sets a value indicating whether the mesh subclass marker has been read.
	/// </summary>
	public bool SubclassMarker { get; set; }

	protected override void build(CadDocumentBuilder builder)
	{
		base.build(builder);
	}
}
