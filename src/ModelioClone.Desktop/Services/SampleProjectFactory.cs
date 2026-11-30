using ModelioClone.Core.Diagrams;
using ModelioClone.Core.Model;
using ModelioClone.Core.Modules;
using ModelioClone.Core.Project;

namespace ModelioClone.Desktop;

public static class SampleProjectFactory
{
    public static ProjectModel CreateDemoProject(ModuleRegistry registry)
    {
        var project = new ProjectModel
        {
            Name = "OnlineShoppingCart",
            Description = "Demo UML project: Class, Sequence, Activity and State diagrams"
        };

        BuildClassDiagram(project, registry);
        BuildSequenceDiagram(project, registry);
        BuildActivityDiagram(project, registry);
        BuildStateDiagram(project, registry);

        return project;
    }

    private static void BuildClassDiagram(ProjectModel project, ModuleRegistry registry)
    {
        var pkg = new ModelElement { Name = "Domain", ElementType = "uml:Package" };
        project.AddElement(project.RootPackage.Id, pkg);

        var iPayment = new ModelElement
        {
            Name = "IPaymentGateway",
            ElementType = "uml:Interface",
            Operations =
            [
                new ModelOperation
                {
                    Name = "Charge",
                    ReturnType = "bool",
                    IsAbstract = true,
                    Parameters = [new ModelParameter { Name = "amount", TypeName = "decimal" }]
                }
            ]
        };

        var cardPayment = new ModelElement
        {
            Name = "CreditCardPayment",
            ElementType = "uml:Class",
            Attributes = [new ModelAttribute { Name = "provider", TypeName = "string" }],
            Operations =
            [
                new ModelOperation
                {
                    Name = "Charge",
                    ReturnType = "bool",
                    Parameters = [new ModelParameter { Name = "amount", TypeName = "decimal" }]
                }
            ]
        };

        var order = new ModelElement
        {
            Name = "Order",
            ElementType = "uml:Class",
            Attributes =
            [
                new ModelAttribute { Name = "id", TypeName = "int" },
                new ModelAttribute { Name = "total", TypeName = "decimal" }
            ],
            Operations = [new ModelOperation { Name = "CalculateTotal", ReturnType = "decimal" }]
        };

        var orderItem = new ModelElement
        {
            Name = "OrderItem",
            ElementType = "uml:Class",
            Attributes =
            [
                new ModelAttribute { Name = "sku", TypeName = "string" },
                new ModelAttribute { Name = "quantity", TypeName = "int" }
            ]
        };

        var statusEnum = new ModelElement
        {
            Name = "OrderStatus",
            ElementType = "uml:Enum",
            Attributes =
            [
                new ModelAttribute { Name = "Pending", TypeName = "OrderStatus", Visibility = VisibilityKind.Public },
                new ModelAttribute { Name = "Paid", TypeName = "OrderStatus", Visibility = VisibilityKind.Public },
                new ModelAttribute { Name = "Shipped", TypeName = "OrderStatus", Visibility = VisibilityKind.Public }
            ]
        };

        project.AddElement(pkg.Id, iPayment);
        project.AddElement(pkg.Id, cardPayment);
        project.AddElement(pkg.Id, order);
        project.AddElement(pkg.Id, orderItem);
        project.AddElement(pkg.Id, statusEnum);

        var relReal = new ModelRelation { RelationType = "uml:Realization", SourceId = cardPayment.Id, TargetId = iPayment.Id };
        var relComp = new ModelRelation
        {
            RelationType = "uml:Composition",
            SourceId = order.Id,
            TargetId = orderItem.Id,
            SourceMultiplicity = "1",
            TargetRole = "items",
            TargetMultiplicity = "1..*",
            Navigability = NavigabilityKind.SourceToTarget
        };
        var relDep = new ModelRelation { RelationType = "uml:Dependency", SourceId = order.Id, TargetId = iPayment.Id, Name = "uses" };
        var relAssoc = new ModelRelation
        {
            RelationType = "uml:Association",
            SourceId = order.Id,
            TargetId = statusEnum.Id,
            TargetRole = "status",
            TargetMultiplicity = "1",
            Navigability = NavigabilityKind.SourceToTarget
        };
        project.Relations.AddRange([relReal, relComp, relDep, relAssoc]);

        var diagram = new Diagram
        {
            Name = "Domain Class Diagram",
            DiagramType = "uml:ClassDiagram",
            OwnerElementId = pkg.Id
        };

        var nPayIface = MakeNode(iPayment, 460, 40, 220, 95, registry);
        var nCard = MakeNode(cardPayment, 460, 230, 220, 115, registry);
        var nOrder = MakeNode(order, 60, 120, 210, 130, registry);
        var nItem = MakeNode(orderItem, 60, 340, 190, 105, registry);
        var nStatus = MakeNode(statusEnum, 330, 390, 190, 115, registry);

        diagram.Nodes.AddRange([nPayIface, nCard, nOrder, nItem, nStatus]);
        diagram.Edges.AddRange([
            new DiagramEdge { RelationId = relReal.Id, SourceNodeId = nCard.Id, TargetNodeId = nPayIface.Id },
            new DiagramEdge { RelationId = relComp.Id, SourceNodeId = nOrder.Id, TargetNodeId = nItem.Id },
            new DiagramEdge { RelationId = relDep.Id, SourceNodeId = nOrder.Id, TargetNodeId = nPayIface.Id },
            new DiagramEdge { RelationId = relAssoc.Id, SourceNodeId = nOrder.Id, TargetNodeId = nStatus.Id }
        ]);
        project.Diagrams.Add(diagram);
    }

    private static void BuildSequenceDiagram(ProjectModel project, ModuleRegistry registry)
    {
        var pkg = new ModelElement { Name = "Interactions", ElementType = "uml:Package" };
        project.AddElement(project.RootPackage.Id, pkg);

        var customer = new ModelElement { Name = "Customer", ElementType = "uml:Actor" };
        var orderSvc = new ModelElement { Name = ":OrderService", ElementType = "uml:Lifeline" };
        var payGw = new ModelElement { Name = ":PaymentGateway", ElementType = "uml:Lifeline" };

        project.AddElement(pkg.Id, customer);
        project.AddElement(pkg.Id, orderSvc);
        project.AddElement(pkg.Id, payGw);

        var m1 = new ModelRelation { RelationType = "uml:Message", SourceId = customer.Id, TargetId = orderSvc.Id, Name = "placeOrder(cart)" };
        var m2 = new ModelRelation { RelationType = "uml:Message", SourceId = orderSvc.Id, TargetId = payGw.Id, Name = "charge(total)" };
        var m3 = new ModelRelation { RelationType = "uml:ReturnMessage", SourceId = payGw.Id, TargetId = orderSvc.Id, Name = "ok: true" };
        var m4 = new ModelRelation { RelationType = "uml:ReturnMessage", SourceId = orderSvc.Id, TargetId = customer.Id, Name = "confirmation" };
        project.Relations.AddRange([m1, m2, m3, m4]);

        var diagram = new Diagram
        {
            Name = "Checkout Sequence",
            DiagramType = "uml:SequenceDiagram",
            OwnerElementId = pkg.Id
        };

        var nCust = MakeNode(customer, 70, 40, 80, 340, registry);
        var nSvc = MakeNode(orderSvc, 280, 40, 150, 340, registry);
        var nPay = MakeNode(payGw, 540, 40, 160, 340, registry);

        diagram.Nodes.AddRange([nCust, nSvc, nPay]);
        diagram.Edges.AddRange([
            new DiagramEdge { RelationId = m1.Id, SourceNodeId = nCust.Id, TargetNodeId = nSvc.Id, IsOrthogonal = false, Waypoints = [new DiagramPoint(230, 160)] },
            new DiagramEdge { RelationId = m2.Id, SourceNodeId = nSvc.Id, TargetNodeId = nPay.Id, IsOrthogonal = false, Waypoints = [new DiagramPoint(480, 210)] },
            new DiagramEdge { RelationId = m3.Id, SourceNodeId = nPay.Id, TargetNodeId = nSvc.Id, IsOrthogonal = false, Waypoints = [new DiagramPoint(480, 270)] },
            new DiagramEdge { RelationId = m4.Id, SourceNodeId = nSvc.Id, TargetNodeId = nCust.Id, IsOrthogonal = false, Waypoints = [new DiagramPoint(230, 320)] }
        ]);
        project.Diagrams.Add(diagram);
    }

    private static void BuildActivityDiagram(ProjectModel project, ModuleRegistry registry)
    {
        var pkg = new ModelElement { Name = "Activities", ElementType = "uml:Package" };
        project.AddElement(project.RootPackage.Id, pkg);

        var init = new ModelElement { Name = "Start", ElementType = "uml:ActivityInitial" };
        var validate = new ModelElement { Name = "Validate Stock", ElementType = "uml:Action" };
        var decision = new ModelElement { Name = "In Stock?", ElementType = "uml:Decision" };
        var ship = new ModelElement { Name = "Ship Order", ElementType = "uml:Action" };
        var cancel = new ModelElement { Name = "Cancel Order", ElementType = "uml:Action" };
        var final = new ModelElement { Name = "End", ElementType = "uml:ActivityFinal" };

        project.AddElement(pkg.Id, init);
        project.AddElement(pkg.Id, validate);
        project.AddElement(pkg.Id, decision);
        project.AddElement(pkg.Id, ship);
        project.AddElement(pkg.Id, cancel);
        project.AddElement(pkg.Id, final);

        var f1 = new ModelRelation { RelationType = "uml:ControlFlow", SourceId = init.Id, TargetId = validate.Id };
        var f2 = new ModelRelation { RelationType = "uml:ControlFlow", SourceId = validate.Id, TargetId = decision.Id };
        var f3 = new ModelRelation { RelationType = "uml:ControlFlow", SourceId = decision.Id, TargetId = ship.Id, Name = "[yes]" };
        var f4 = new ModelRelation { RelationType = "uml:ControlFlow", SourceId = decision.Id, TargetId = cancel.Id, Name = "[no]" };
        var f5 = new ModelRelation { RelationType = "uml:ControlFlow", SourceId = ship.Id, TargetId = final.Id };
        var f6 = new ModelRelation { RelationType = "uml:ControlFlow", SourceId = cancel.Id, TargetId = final.Id };
        project.Relations.AddRange([f1, f2, f3, f4, f5, f6]);

        var diagram = new Diagram
        {
            Name = "Order Fulfillment Activity",
            DiagramType = "uml:ActivityDiagram",
            OwnerElementId = pkg.Id
        };

        var nInit = MakeNode(init, 50, 160, 36, 36, registry);
        var nVal = MakeNode(validate, 140, 150, 150, 56, registry);
        var nDec = MakeNode(decision, 350, 148, 60, 60, registry);
        var nShip = MakeNode(ship, 490, 70, 150, 56, registry);
        var nCancel = MakeNode(cancel, 490, 230, 150, 56, registry);
        var nFinal = MakeNode(final, 710, 160, 38, 38, registry);

        diagram.Nodes.AddRange([nInit, nVal, nDec, nShip, nCancel, nFinal]);
        diagram.Edges.AddRange([
            new DiagramEdge { RelationId = f1.Id, SourceNodeId = nInit.Id, TargetNodeId = nVal.Id },
            new DiagramEdge { RelationId = f2.Id, SourceNodeId = nVal.Id, TargetNodeId = nDec.Id },
            new DiagramEdge { RelationId = f3.Id, SourceNodeId = nDec.Id, TargetNodeId = nShip.Id },
            new DiagramEdge { RelationId = f4.Id, SourceNodeId = nDec.Id, TargetNodeId = nCancel.Id },
            new DiagramEdge { RelationId = f5.Id, SourceNodeId = nShip.Id, TargetNodeId = nFinal.Id },
            new DiagramEdge { RelationId = f6.Id, SourceNodeId = nCancel.Id, TargetNodeId = nFinal.Id }
        ]);
        project.Diagrams.Add(diagram);
    }

    private static void BuildStateDiagram(ProjectModel project, ModuleRegistry registry)
    {
        var pkg = new ModelElement { Name = "States", ElementType = "uml:Package" };
        project.AddElement(project.RootPackage.Id, pkg);

        var init = new ModelElement { Name = "Init", ElementType = "uml:InitialState" };
        var pending = new ModelElement { Name = "Pending", ElementType = "uml:State", Documentation = "entry / reserveStock()" };
        var paid = new ModelElement { Name = "Paid", ElementType = "uml:State", Documentation = "entry / emitReceipt()" };
        var shipped = new ModelElement { Name = "Shipped", ElementType = "uml:State" };
        var final = new ModelElement { Name = "Closed", ElementType = "uml:FinalState" };

        project.AddElement(pkg.Id, init);
        project.AddElement(pkg.Id, pending);
        project.AddElement(pkg.Id, paid);
        project.AddElement(pkg.Id, shipped);
        project.AddElement(pkg.Id, final);

        var t1 = new ModelRelation { RelationType = "uml:Transition", SourceId = init.Id, TargetId = pending.Id };
        var t2 = new ModelRelation { RelationType = "uml:Transition", SourceId = pending.Id, TargetId = paid.Id, Name = "pay()" };
        var t3 = new ModelRelation { RelationType = "uml:Transition", SourceId = paid.Id, TargetId = shipped.Id, Name = "ship()" };
        var t4 = new ModelRelation { RelationType = "uml:Transition", SourceId = shipped.Id, TargetId = final.Id, Name = "deliver()" };
        project.Relations.AddRange([t1, t2, t3, t4]);

        var diagram = new Diagram
        {
            Name = "Order State Machine",
            DiagramType = "uml:StateDiagram",
            OwnerElementId = pkg.Id
        };

        var nInit = MakeNode(init, 40, 150, 36, 36, registry);
        var nPend = MakeNode(pending, 130, 130, 160, 76, registry);
        var nPaid = MakeNode(paid, 350, 130, 160, 76, registry);
        var nShip = MakeNode(shipped, 570, 130, 140, 76, registry);
        var nFinal = MakeNode(final, 770, 150, 38, 38, registry);

        diagram.Nodes.AddRange([nInit, nPend, nPaid, nShip, nFinal]);
        diagram.Edges.AddRange([
            new DiagramEdge { RelationId = t1.Id, SourceNodeId = nInit.Id, TargetNodeId = nPend.Id },
            new DiagramEdge { RelationId = t2.Id, SourceNodeId = nPend.Id, TargetNodeId = nPaid.Id },
            new DiagramEdge { RelationId = t3.Id, SourceNodeId = nPaid.Id, TargetNodeId = nShip.Id },
            new DiagramEdge { RelationId = t4.Id, SourceNodeId = nShip.Id, TargetNodeId = nFinal.Id }
        ]);
        project.Diagrams.Add(diagram);
    }

    private static DiagramNode MakeNode(ModelElement e, double x, double y, double w, double h, ModuleRegistry reg) =>
        new()
        {
            ElementId = e.Id,
            X = x,
            Y = y,
            Width = w,
            Height = h,
            Style = reg.GetDefaultStyle(e.ElementType)
        };
}