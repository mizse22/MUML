using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop.Services;

public static class SampleProjectFactory
{
    public static ProjectModel CreateDemoProject(ModuleRegistry registry)
    {
        var project = new ProjectModel
        {
            Name = "ShoppingCartDemo",
            Description = "Multi-standard Modelio sample (UML2 + BPMN2 + ArchiMate)."
        };

        var domain = new ModelElement { Name = "Shopping Cart", ElementType = "uml:Package", ParentId = project.RootPackage.Id };
        var cart = new ModelElement { Name = "Cart", ElementType = "uml:Class", ParentId = domain.Id };
        cart.Attributes.Add(new ModelAttribute { Name = "items", TypeName = "List<CartItem>" });
        var item = new ModelElement { Name = "CartItem", ElementType = "uml:Class", ParentId = domain.Id };
        item.Attributes.Add(new ModelAttribute { Name = "quantity", TypeName = "int" });
        domain.Children.Add(cart);
        domain.Children.Add(item);
        project.RootPackage.Children.Add(domain);

        var diagram = new Diagram
        {
            Name = "Shopping Cart Class Diagram",
            DiagramType = "uml:ClassDiagram",
            OwnerElementId = project.RootPackage.Id
        };
        diagram.Nodes.Add(new DiagramNode { ElementId = cart.Id, X = 80, Y = 80, Style = registry.GetDefaultStyle(cart.ElementType) });
        diagram.Nodes.Add(new DiagramNode { ElementId = item.Id, X = 360, Y = 80, Style = registry.GetDefaultStyle(item.ElementType) });
        project.Diagrams.Add(diagram);
        return project;
    }

    public static ProjectModel CreateShoppingCartDemo(ModuleRegistry registry) => CreateDemoProject(registry);
}
