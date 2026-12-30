using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using GoPrevis.Mcp;

namespace GoPrevis;

public static class AiToolSchema
{
    // Direct providers require every property to be present under strict tool calling.
    // Derive both clients' field shapes from the same version of the editor API.
    public static JsonObject Inspection(string tool)
    {
        var declaration = EditorToolCatalog.List()["tools"]!.AsArray().Single(entry => entry!["name"]!.GetValue<string>() == tool)!;
        var schema = declaration["inputSchema"]!.DeepClone().AsObject();
        var fields = schema["properties"]!.AsObject();
        var required = schema["required"]!.AsArray();
        if (tool == "inspect_view")
            fields["source"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("current", "draft") };
        foreach (var name in fields.Select(pair => pair.Key).ToArray())
        {
            if (required.Any(item => item!.GetValue<string>() == name)) continue;
            fields[name] = new JsonObject { ["anyOf"] = new JsonArray(fields[name]!.DeepClone(), new JsonObject { ["type"] = "null" }) };
            required.Add(name);
        }
        return schema;
    }
    public static JsonObject For(Type type)
    {
        if(Nullable.GetUnderlyingType(type) is {} valueType)
            return new JsonObject{["anyOf"]=new JsonArray(For(valueType),new JsonObject{["type"]="null"})};
        if(type==typeof(string))return new(){["type"]="string"};
        if(type==typeof(bool))return new(){["type"]="boolean"};
        if(type==typeof(int))return new(){["type"]="integer"};
        if(type==typeof(float)||type==typeof(double))return new(){["type"]="number"};
        if(type.IsArray)return new(){["type"]="array",["items"]=For(type.GetElementType()!)};
        if(type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(System.Collections.Generic.List<>))return new(){["type"]="array",["items"]=For(type.GetGenericArguments()[0])};
        var properties=new JsonObject();var required=new JsonArray();
        foreach(var property in type.GetProperties(BindingFlags.Public|BindingFlags.Instance))
        {
            string name=JsonNamingPolicy.CamelCase.ConvertName(property.Name);var schema=For(property.PropertyType);
            if(property.Name=="BackgroundColor"){schema["minItems"]=4;schema["maxItems"]=4;}
            if(property.Name=="Easing")schema["enum"]=new JsonArray(KeyInterpolation.Modes.Select(mode=>(JsonNode)JsonValue.Create(mode)!).ToArray());
            if(type==typeof(AiFollow)&&property.Name=="Axis")schema["enum"]=new JsonArray("X","Y","Z");
            if(type==typeof(AiHandOver)&&property.Name=="Action")schema["enum"]=new JsonArray("Attach","Release","Remove");
            if(type==typeof(AiReach)&&property.Name=="Hand")schema["enum"]=new JsonArray("","LeftHand","RightHand");
            if(type==typeof(AiShape)&&property.Name=="Type")schema["enum"]=new JsonArray(ParametricShapes.Types.Select(name=>(JsonNode)JsonValue.Create(name)!).ToArray());
            if(type==typeof(AiShapeValue)&&property.Name=="Name")schema["enum"]=new JsonArray(ParametricShapes.Types.SelectMany(ParametricShapes.Parameters).Select(p=>p.Key).Distinct().Select(name=>(JsonNode)JsonValue.Create(name)!).ToArray());
            if(property.Name=="Channel")schema["enum"]=new JsonArray("Position","Rotation","Scale","Lens");
            if(property.Name=="TravelFacing")schema["enum"]=new JsonArray("Forward","Backward","Left","Right","Fixed","InPlace","Manual");
            if(property.Name is "PathTiming" or "AimPathTiming")schema["enum"]=new JsonArray("Authored","Constant speed","Smooth authored");
            if(property.Name=="Intent")schema["enum"]=new JsonArray("Auto","Static","Follow","Orbit","Dolly","Crane","Path","Manual");
            if(type==typeof(AiCameraMovement)&&property.Name=="Mode")schema["enum"]=new JsonArray("None","Orbit","Path");
            if(!property.PropertyType.IsValueType && new NullabilityInfoContext().Create(property).ReadState==NullabilityState.Nullable)schema=new JsonObject{["anyOf"]=new JsonArray(schema,new JsonObject{["type"]="null"})};
            properties[name]=schema;required.Add(name);
        }
        return new(){["type"]="object",["properties"]=properties,["required"]=required,["additionalProperties"]=false};
    }
    public static JsonObject Search()=>new(){["type"]="object",["properties"]=new JsonObject{["kind"]=new JsonObject{["type"]="string",["enum"]=new JsonArray("models","motions","poses")},["query"]=new JsonObject{["type"]="string"},["family"]=new JsonObject{["type"]="string"}},["required"]=new JsonArray("kind","query","family"),["additionalProperties"]=false};
    public static JsonObject Empty()=>new(){["type"]="object",["properties"]=new JsonObject(),["required"]=new JsonArray(),["additionalProperties"]=false};
    public static JsonObject StringArgument(string name)=>new(){["type"]="object",["properties"]=new JsonObject{[name]=new JsonObject{["type"]="string"}},["required"]=new JsonArray(name),["additionalProperties"]=false};
    public static JsonObject VisualAssessment()=>new(){["type"]="object",["properties"]=new JsonObject{["planId"]=new JsonObject{["type"]="string"},["decision"]=new JsonObject{["type"]="string",["enum"]=new JsonArray("Accept","Revise")},["notes"]=new JsonObject{["type"]="string"}},["required"]=new JsonArray("planId","decision","notes"),["additionalProperties"]=false};
}
