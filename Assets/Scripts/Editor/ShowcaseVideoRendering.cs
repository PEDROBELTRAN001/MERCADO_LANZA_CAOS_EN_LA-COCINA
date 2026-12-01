#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

public static partial class ShowcaseVideoExporter
{
    private const int Width=1920, Height=1080, Fps=30;
    private const float Duration=8f;
    private const int CaptureLayer=30;
    private static readonly Vector3 Stage=new Vector3(0,1000,0);
    private static readonly BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static readonly List<Object> Owned=new List<Object>();
    private static Camera captureCamera;
    private static RenderTexture target;
    private static Texture2D pixels;
    private static GameObject playerTemplate;
    private static string output, work, ffmpeg;
    private static bool whiteBackground;
    private static readonly List<string> Diagnostics=new List<string>();

    private sealed class ClipSpec
    {
        public string File, Name, Action, Path;
        public int Kind;
        public ClipSpec(string file,string name,string action,string path,int kind)
        {File=file;Name=name;Action=action;Path=path;Kind=kind;}
    }
    private static readonly ClipSpec[] Clips={
        new ClipSpec("01_Tomas","Tomás","Camina y ofrece un plato paceño",null,0),
        new ClipSpec("02_Rival","El Rival","Prepara un sabotaje con sal",null,1),
        new ClipSpec("03_Dona_Rosa","Doña Rosa","Remueve la olla y atiende su cocina",ModelPaths[0],2),
        new ClipSpec("04_Cholita_Pacena","Cholita Paceña","Saludo y baile de bienvenida",ModelPaths[1],3),
        new ClipSpec("05_Capibara_Policia","Capibara policía","Patrulla, revisa su equipo y saluda",ModelPaths[2],4),
        new ClipSpec("06_Capibara_Mercado","Capibara del mercado","Pasea, olfatea y come una hojita",ModelPaths[3],5),
        new ClipSpec("07_Perrito","Perrito del mercado","Camina, mueve la cola y olfatea su plato",ModelPaths[4],6),
        new ClipSpec("08_Plato_Paceno","Plato Paceño","Emplatado de choclo, papas, habas y queso","Assets/Prefabs/plato_pacenio.fbx",7),
        new ClipSpec("09_Api_con_Pastel","Api con Pastel","Presentación del api caliente y los pasteles","Assets/Prefabs/ApiConPastel.fbx",8),
        new ClipSpec("10_Sandwich_Chola","Sándwich de Chola","Montaje del pan, carne y acompañamientos","Assets/Prefabs/SandwichDeChola.fbx",9),
        new ClipSpec("11_Ensalada_Frutas","Ensalada de Frutas","Presentación y montaje de frutas y crema","Assets/Prefabs/EnsaladaDeFrutas.fbx",10)
    };

    public static void Preview(){Export(true);}
    public static void ExportAll(){Export(false);}
    public static void ExportPlayerVariants(){Export(false,true);}
    public static void ExportWhiteBackground(){Export(false,false,true);}
    private static void Export(bool preview,bool actorsOnly=false,bool white=false)
    {
        try
        {
            whiteBackground=white;
            output=Path.GetFullPath(white?"Exports/Animaciones_Fondo_Blanco":"Exports/Animaciones_360");
            work=Path.GetFullPath(white?"Temp/ShowcaseVideoWhite":"Temp/ShowcaseVideo");
            Directory.CreateDirectory(output);Directory.CreateDirectory(work);Directory.CreateDirectory(Path.Combine(output,"Vistas_previas"));
            ffmpeg=FindExecutable("ffmpeg.exe");
            File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts),"arial.ttf"),Path.Combine(work,"Arial.ttf"),true);
            EditorSceneManager.OpenScene("Assets/Scenes/KitchenScene.unity");
            playerTemplate=Object.FindAnyObjectByType<PlayerController>().gameObject;
            foreach(var light in Object.FindObjectsByType<Light>())light.enabled=false;
            foreach(var camera in Object.FindObjectsByType<Camera>())camera.enabled=false;
            SetupStage();
            Diagnostics.Clear();
            var selected=Clips.Where(c=>whiteBackground?(c.Kind>=2 && c.Kind<=8):(!actorsOnly || c.Kind<2)).ToArray();
            foreach(var spec in selected)
            {
                using(var subject=new Subject(spec))
                {
                    for(int warm=0;warm<3;warm++){subject.Pose(0f);Frame(subject,0f);Render();}
                    if(preview)
                    {
                        foreach(float time in new[]{.5f,3.5f,6f})
                        {
                            subject.Pose(time);Frame(subject,time);Render();
                            File.WriteAllBytes(Path.Combine(output,"Vistas_previas",spec.File+"_"+time.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+".png"),pixels.EncodeToPNG());
                        }
                    }
                    else Encode(spec,subject);
                    Diagnostics.Add(spec.Name+" | "+spec.Action+" | "+subject.Bounds.size.ToString("F2"));
                }
                UnityEngine.Debug.Log("SHOWCASE: "+spec.File+" completado");
            }
            File.WriteAllLines(Path.Combine(output,"catalogo.txt"),selected.Select(c=>c.File+".mp4 | "+c.Name+" | "+c.Action),new UTF8Encoding(false));
            File.WriteAllText(white?"Logs/showcase-white-result.txt":"Logs/showcase-export-result.txt",
                (preview?"PREVIEW OK: ":"EXPORT OK: ")+selected.Length+" modelos, 1920x1080, 30 fps, 8 segundos y órbita de 360 grados."+(white?" Fondo blanco.":""));
            target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(pixels);
            UnityEngine.Debug.Log("SHOWCASE COMPLETADO: "+output);
        }
        catch(Exception e)
        {
            Directory.CreateDirectory("Logs");File.WriteAllText(white?"Logs/showcase-white-result.txt":"Logs/showcase-export-result.txt","FAIL: "+e);
            UnityEngine.Debug.LogException(e);EditorApplication.Exit(1);
        }
    }
    private static string FindExecutable(string name)
    {
        foreach(string path in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator))
        {string file=Path.Combine(path.Trim('"'),name);if(File.Exists(file))return file;}
        throw new FileNotFoundException(name+" no está disponible en PATH");
    }
    private static void SetupStage()
    {
        ShaderUtil.allowAsyncCompilation=false;
        RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.43f,.5f,.49f);
        var go=new GameObject("Cámara de exportación");captureCamera=go.AddComponent<Camera>();captureCamera.enabled=false;
        captureCamera.clearFlags=CameraClearFlags.SolidColor;captureCamera.backgroundColor=whiteBackground?Color.white:new Color(.035f,.085f,.08f);
        if(whiteBackground)RenderSettings.fog=false;
        captureCamera.fieldOfView=33f;captureCamera.nearClipPlane=.05f;captureCamera.farClipPlane=100f;
        captureCamera.cullingMask=1<<CaptureLayer;captureCamera.allowHDR=false;captureCamera.allowMSAA=true;
        var cameraData=captureCamera.GetUniversalAdditionalCameraData();cameraData.renderPostProcessing=false;cameraData.volumeLayerMask=0;
        target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32){antiAliasing=4};target.Create();
        pixels=new Texture2D(Width,Height,TextureFormat.RGB24,false);
        MakeLight(new Vector3(-3,5,4),1.5f,new Color(1f,.89f,.72f),true);
        MakeLight(new Vector3(4,3,-4),1.25f,new Color(.57f,.82f,1f),false);
        MakeLight(new Vector3(-3,2,-4),.65f,new Color(1f,.66f,.35f),false);
        if(!whiteBackground)
        {
            Primitive(PrimitiveType.Cylinder,"Escenario",Stage+Vector3.down*.12f,new Vector3(11,.12f,11),new Color(.10f,.22f,.19f));
            Primitive(PrimitiveType.Cylinder,"Borde del escenario",Stage+Vector3.down*.24f,new Vector3(11.04f,.035f,11.04f),new Color(.66f,.39f,.12f));
        }
        Owned.Clear(); // Los materiales del escenario viven durante todas las tomas.
    }
    private static void MakeLight(Vector3 direction,float intensity,Color color,bool shadows)
    {
        var light=new GameObject("Luz de estudio").AddComponent<Light>();light.type=LightType.Directional;
        light.transform.rotation=Quaternion.LookRotation(-direction);light.intensity=intensity;light.color=color;
        light.cullingMask=1<<CaptureLayer;light.shadows=shadows?LightShadows.Soft:LightShadows.None;
    }
    private static Material Solid(Color color)
    {
        var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));material.color=color;
        material.SetFloat("_Smoothness",.3f);Owned.Add(material);return material;
    }
    private static GameObject Primitive(PrimitiveType type,string name,Vector3 position,Vector3 scale,Color color,Transform parent=null)
    {
        var go=GameObject.CreatePrimitive(type);go.name=name;go.transform.SetParent(parent,true);
        go.transform.position=position;go.transform.localScale=scale;go.layer=CaptureLayer;
        Object.DestroyImmediate(go.GetComponent<Collider>());go.GetComponent<Renderer>().sharedMaterial=Solid(color);return go;
    }
    private static Bounds VisibleBounds(GameObject root)
    {
        bool found=false;Bounds bounds=default;
        foreach(var r in root.GetComponentsInChildren<Renderer>())
        {
            if(!r.enabled || !r.gameObject.activeInHierarchy || r is LineRenderer)continue;
            if(!found){bounds=r.bounds;found=true;}else bounds.Encapsulate(r.bounds);
        }
        if(!found)throw new Exception("Modelo sin geometría visible: "+root.name);return bounds;
    }
    private static void Normalize(GameObject go,float size,bool byHeight,Vector3 foot)
    {
        var bounds=VisibleBounds(go);float span=byHeight?bounds.size.y:Mathf.Max(bounds.size.x,bounds.size.z);
        go.transform.localScale*=size/Mathf.Max(.0001f,span);bounds=VisibleBounds(go);
        go.transform.position+=foot-new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
    }
    private static void Frame(Subject subject,float time)
    {
        float angle=(18f+360f*time/Duration)*Mathf.Deg2Rad;
        float pitch=(subject.Spec.Kind>=7?32f:subject.Spec.Kind>=5?20f:12f)*Mathf.Deg2Rad;
        Vector3 focus=subject.Bounds.center+Vector3.up*(subject.Spec.Kind>=7?.10f:.03f);
        float distance=subject.Bounds.extents.magnitude/Mathf.Sin(captureCamera.fieldOfView*.5f*Mathf.Deg2Rad)*1.12f;
        Vector3 direction=new Vector3(Mathf.Sin(angle)*Mathf.Cos(pitch),Mathf.Sin(pitch),Mathf.Cos(angle)*Mathf.Cos(pitch));
        captureCamera.transform.SetPositionAndRotation(focus+direction*distance,Quaternion.LookRotation(-direction));
    }
    private static void Render()
    {
        RenderPipeline.SubmitRenderRequest(captureCamera,new UniversalRenderPipeline.SingleCameraRequest{destination=target});
        var previous=RenderTexture.active;RenderTexture.active=target;
        pixels.ReadPixels(new Rect(0,0,Width,Height),0,0,false);pixels.Apply(false);RenderTexture.active=previous;
    }
    private static void Encode(ClipSpec spec,Subject subject)
    {
        File.WriteAllText(Path.Combine(work,"title.txt"),spec.Name,new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(work,"action.txt"),spec.Action,new UTF8Encoding(false));
        string filter="vflip,drawbox=x=46:y=40:w=920:h=114:color=0x051a17@0.74:t=fill,"+
            "drawtext=fontfile=Arial.ttf:textfile=title.txt:fontcolor=0xf5c77b:fontsize=44:x=66:y=54,"+
            "drawtext=fontfile=Arial.ttf:textfile=action.txt:fontcolor=0xe1eae3:fontsize=25:x=68:y=112,"+
            "drawtext=fontfile=Arial.ttf:text='MERCADO LANZA  /  ANIMACIONES 360':fontcolor=0xb2c7bd:fontsize=22:x=64:y=h-56";
        if(whiteBackground)
            filter="vflip,drawtext=fontfile=Arial.ttf:textfile=title.txt:fontcolor=0x153c32:fontsize=44:x=66:y=54,"+
                "drawtext=fontfile=Arial.ttf:textfile=action.txt:fontcolor=0x364640:fontsize=25:x=68:y=112,"+
                "drawtext=fontfile=Arial.ttf:text='MERCADO LANZA  /  ANIMACIONES 360':fontcolor=0x52645a:fontsize=22:x=64:y=h-56";
        var start=new ProcessStartInfo(ffmpeg,"-y -hide_banner -loglevel error -f rawvideo -pixel_format rgb24 -video_size "+Width+"x"+Height+
            " -framerate "+Fps+" -i pipe:0 -an -vf \""+filter+"\" -c:v libx264 -preset fast -crf 18 -pix_fmt yuv420p -movflags +faststart \""+Path.Combine(output,spec.File+".mp4")+"\"")
            {WorkingDirectory=work,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true};
        using(var process=Process.Start(start))
        {
            string error="";process.ErrorDataReceived+=(sender,e)=>{if(e.Data!=null)error+=e.Data+"\n";};process.BeginErrorReadLine();
            var buffer=new byte[Width*Height*3];
            for(int frame=0;frame<(int)(Duration*Fps);frame++)
            {
                float time=frame/(float)Fps;subject.Pose(time);Frame(subject,time);Render();
                pixels.GetRawTextureData<byte>().CopyTo(buffer);process.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                if(frame==0 || frame==Fps*3 || frame==Fps*6)
                    File.WriteAllBytes(Path.Combine(output,"Vistas_previas",spec.File+"_"+frame+".png"),pixels.EncodeToPNG());
            }
            process.StandardInput.Close();process.WaitForExit();if(process.ExitCode!=0)throw new Exception("FFmpeg: "+error);
        }
    }

    private sealed class Subject:IDisposable
    {
        public ClipSpec Spec;public Bounds Bounds;
        private GameObject root,model,food;
        private Animator animator;private TomasAvatar avatar;
        private CharacterVisualRig rig;
        private Vector3 modelPosition;private Quaternion modelRotation;
        private readonly Dictionary<Transform,Quaternion> rest=new Dictionary<Transform,Quaternion>();
        private readonly List<MeshMotion> meshes=new List<MeshMotion>();
        private readonly List<Transform> ingredients=new List<Transform>();
        private readonly Dictionary<Transform,Vector3> positions=new Dictionary<Transform,Vector3>();
        private readonly List<GameObject> salt=new List<GameObject>();
        private Transform spoon;private Vector3 spoonPosition;
        public Subject(ClipSpec spec)
        {
            Spec=spec;root=new GameObject(spec.Name);root.transform.position=Stage;
            model=Object.Instantiate(spec.Kind<2?playerTemplate:AssetDatabase.LoadAssetAtPath<GameObject>(spec.Path),root.transform);
            model.transform.localPosition=Vector3.zero;model.transform.localRotation=Quaternion.identity;
            foreach(var t in model.GetComponentsInChildren<Transform>(true))t.gameObject.layer=CaptureLayer;
            foreach(var collider in model.GetComponentsInChildren<Collider>(true))collider.enabled=false;
            foreach(var body in model.GetComponentsInChildren<Rigidbody>(true)){body.isKinematic=true;body.useGravity=false;}
            foreach(var behaviour in model.GetComponentsInChildren<MonoBehaviour>(true))behaviour.enabled=false;
            foreach(var renderer in model.GetComponentsInChildren<Renderer>(true))
                if(renderer.name=="MarcadorFrente")
                {
                    Vector3 direction=renderer.bounds.center-VisibleBounds(model).center;
                    if(Vector3.Dot(direction,Vector3.forward)<0)model.transform.Rotate(0,180,0);
                    renderer.gameObject.SetActive(false);
                }
            if(spec.Kind==2 || spec.Kind==3)
            {
                var eyes=model.GetComponentsInChildren<Renderer>().FirstOrDefault(r=>r.name=="Ojos");
                if(eyes!=null && Vector3.Dot(eyes.bounds.center-VisibleBounds(model).center,Vector3.forward)<0)model.transform.Rotate(0,180,0);
            }
            if(spec.Kind<2)
            {
                animator=model.GetComponentInChildren<Animator>();animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;animator.applyRootMotion=false;
                animator.Rebind();animator.Update(0f);
                avatar=model.GetComponent<TomasAvatar>()??model.AddComponent<TomasAvatar>();
                typeof(TomasAvatar).GetMethod("Start",Private).Invoke(avatar,null);avatar.enabled=false;avatar.SetNecktie(spec.Kind==1);
            }
            Normalize(model,spec.Kind>=7?2.35f:spec.Kind>=5?1.25f:2.6f,spec.Kind<7,Stage+Vector3.up*.03f);
            modelPosition=model.transform.localPosition;modelRotation=model.transform.localRotation;
            var bodyBounds=VisibleBounds(model);
            if(spec.Kind==2 || spec.Kind==3 || spec.Kind==5 || spec.Kind==6)
                foreach(var filter in model.GetComponentsInChildren<MeshFilter>())
                    if(filter.name!="Cucharon")meshes.Add(new MeshMotion(filter,root.transform,bodyBounds,spec.Kind));
            rig=model.GetComponentInChildren<CharacterVisualRig>();
            if(rig!=null)
            {
                foreach(var joint in new[]{rig.leftArm,rig.rightArm,rig.leftLeg,rig.rightLeg,rig.head,rig.torso})if(joint!=null)rest[joint]=joint.localRotation;
                rig.SetSabotageMarked(false);
            }
            if(spec.Kind<2)
            {
                if(spec.Kind==1)
                {
                    Primitive(PrimitiveType.Cube,"Corbata roja",Stage+new Vector3(0,1.43f,.59f),new Vector3(.11f,.40f,.035f),new Color(.55f,.04f,.06f),model.transform);
                    Primitive(PrimitiveType.Sphere,"Nudo de corbata",Stage+new Vector3(0,1.65f,.59f),new Vector3(.13f,.12f,.045f),new Color(.55f,.04f,.06f),model.transform);
                }
                food=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/plato_pacenio.fbx"),root.transform);
                Normalize(food,.75f,false,Stage+new Vector3(0,1.05f,.8f));SetLayer(food);
                if(spec.Kind==1)for(int i=0;i<6;i++)salt.Add(Primitive(PrimitiveType.Sphere,"Sal",Stage,Vector3.one*.025f,Color.white,root.transform));
            }
            if(spec.Kind==2)
            {
                spoon=model.GetComponentsInChildren<Transform>().FirstOrDefault(t=>t.name=="Cucharon");
                if(spoon!=null)spoon.gameObject.SetActive(false);
                Vector3 pot=Stage+new Vector3(0,.94f,.85f);
                Primitive(PrimitiveType.Cylinder,"Olla",pot,new Vector3(.7f,.19f,.7f),new Color(.34f,.38f,.39f),root.transform);
                Primitive(PrimitiveType.Cylinder,"Sopa",pot+Vector3.up*.2f,new Vector3(.61f,.01f,.61f),new Color(.61f,.26f,.08f),root.transform);
                Primitive(PrimitiveType.Cylinder,"Mesa de cocina",Stage+new Vector3(0,.42f,.85f),new Vector3(.9f,.42f,.9f),new Color(.22f,.12f,.07f),root.transform);
                spoon=new GameObject("Cucharón de la toma").transform;spoon.SetParent(root.transform,false);spoon.localPosition=new Vector3(.12f,1.30f,.85f);
                Primitive(PrimitiveType.Cylinder,"Mango",spoon.position+Vector3.up*.15f,new Vector3(.026f,.24f,.026f),new Color(.46f,.27f,.10f),spoon);
                Primitive(PrimitiveType.Sphere,"Cuchara",spoon.position-Vector3.up*.08f,new Vector3(.15f,.035f,.13f),new Color(.54f,.56f,.57f),spoon);
                spoonPosition=spoon.localPosition;
            }
            if(spec.Kind==5 || spec.Kind==6)
            {
                Primitive(PrimitiveType.Cylinder,"Platito",Stage+new Vector3(0,.06f,1.15f),new Vector3(.65f,.055f,.65f),new Color(.82f,.75f,.53f),root.transform);
                Primitive(PrimitiveType.Sphere,"Comida",Stage+new Vector3(0,.14f,1.15f),new Vector3(.38f,.09f,.32f),spec.Kind==5?new Color(.24f,.52f,.13f):new Color(.37f,.17f,.06f),root.transform);
            }
            if(spec.Kind>=7)
            {
                foreach(var t in model.GetComponentsInChildren<Transform>())
                    if(t!=model.transform && t.GetComponent<Renderer>()!=null && !t.name.ToLowerInvariant().Contains("plato") && !t.name.ToLowerInvariant().Contains("jarra"))
                    {ingredients.Add(t);positions[t]=t.localPosition;}
            }
            Bounds=VisibleBounds(root);Bounds.Expand(spec.Kind>=7?.20f:.12f);
            UnityEngine.Debug.Log("SHOWCASE ENCUADRE: "+spec.Name+" "+Bounds);
        }
        private static void SetLayer(GameObject go){foreach(var t in go.GetComponentsInChildren<Transform>(true))t.gameObject.layer=CaptureLayer;}
        public void Pose(float time)
        {
            float phase=time*Mathf.PI*2f;
            model.transform.localPosition=modelPosition;model.transform.localRotation=modelRotation;
            if(animator!=null)
            {
                animator.SetBool("isWalking",time<1.8f || time>6.8f);animator.Update(1f/Fps);
                float carrying=Mathf.SmoothStep(0,1,Mathf.Clamp01((time-1.3f)*1.6f))*Mathf.SmoothStep(0,1,Mathf.Clamp01((7.2f-time)*2));
                // Gesto de servir sobre la animación original, sin alterar el rig del FBX.
                float bow=carrying*(7f+5f*Mathf.Sin(time*1.3f));
                model.transform.RotateAround(Stage,Vector3.right,bow);
                model.transform.position+=Vector3.up*(Stage.y+.03f-VisibleBounds(model).min.y);
                Vector3 offer=Stage+new Vector3(0,1.02f,.67f+Mathf.Sin(time*.8f)*.04f);
                food.transform.position=offer-Vector3.up*.10f;
                for(int i=0;i<salt.Count;i++)
                {
                    salt[i].SetActive(time>2f && time<6.5f);float drop=Mathf.Repeat(time*2f+i*.18f,1f);
                    salt[i].transform.position=offer+new Vector3(.18f-i*.025f,.38f*(1f-drop),0);
                }
            }
            foreach(var mesh in meshes)mesh.Pose(time);
            if(Spec.Kind==2 || Spec.Kind==3)
            {
                model.transform.localPosition=modelPosition+Vector3.up*(Mathf.Sin(phase)*.012f);
                model.transform.localRotation=Quaternion.AngleAxis(Mathf.Sin(phase*.5f)*2.5f,Vector3.forward)*modelRotation;
                if(spoon!=null){spoon.localPosition=spoonPosition+new Vector3(Mathf.Cos(phase)*.13f,0,Mathf.Sin(phase)*.13f);spoon.localRotation=Quaternion.Euler(12f*Mathf.Sin(phase),0,12f*Mathf.Cos(phase));}
            }
            if(rig!=null && Spec.Kind==4)
            {
                foreach(var pair in rest)pair.Key.localRotation=pair.Value;
                float wave=Mathf.Sin(Mathf.PI*Mathf.Clamp01((time-2f)/4f));
                if(rig.rightArm!=null)rig.rightArm.localRotation=rest[rig.rightArm]*Quaternion.Euler(-wave*105f,Mathf.Sin(phase)*wave*12f,0);
                if(rig.leftArm!=null)rig.leftArm.localRotation=rest[rig.leftArm]*Quaternion.Euler(-18f-8f*Mathf.Sin(phase*.5f),0,0);
                if(rig.head!=null)rig.head.localRotation=rest[rig.head]*Quaternion.Euler(Mathf.Sin(phase*.5f)*5f,Mathf.Sin(phase*.25f)*10f,0);
                if(rig.leftLeg!=null)rig.leftLeg.localRotation=rest[rig.leftLeg]*Quaternion.Euler(Mathf.Sin(phase)*10f,0,0);
                if(rig.rightLeg!=null)rig.rightLeg.localRotation=rest[rig.rightLeg]*Quaternion.Euler(-Mathf.Sin(phase)*10f,0,0);
            }
            if(Spec.Kind>=7)
            {
                int index=0;foreach(var part in ingredients)
                {
                    float settle=Mathf.Clamp01((time-index*.06f)/1.4f);
                    float lift=(1f-Mathf.SmoothStep(0,1,settle))*.26f+Mathf.Sin(phase*.5f+index)*.004f;
                    part.localPosition=positions[part]+Vector3.up*(lift/model.transform.lossyScale.y);index++;
                }
            }
        }
        public void Dispose()
        {
            if(avatar!=null)
            {
                var created=(IList)typeof(TomasAvatar).GetField("created",Private).GetValue(avatar);
                foreach(Object item in created)Owned.Add(item);created.Clear();
            }
            Object.DestroyImmediate(root);
            foreach(var mesh in meshes)mesh.Dispose();
            foreach(var owned in Owned)if(owned!=null)Object.DestroyImmediate(owned);Owned.Clear();
        }
    }

    private sealed class MeshMotion:IDisposable
    {
        private Mesh mesh;private Vector3[] source,normals,changed,changedNormals;
        private Matrix4x4 toRoot,fromRoot;private float bottom,height,width,length,centerZ;private int kind;
        public MeshMotion(MeshFilter filter,Transform root,Bounds bounds,int type)
        {
            kind=type;var original=filter.sharedMesh;
            using(var data=MeshUtility.AcquireReadOnlyMeshData(original))
            {
                var item=data[0];int count=item.vertexCount;
                using(var v=new NativeArray<Vector3>(count,Allocator.Temp)){item.GetVertices(v);source=v.ToArray();}
                using(var n=new NativeArray<Vector3>(count,Allocator.Temp)){item.GetNormals(n);normals=n.ToArray();}
                mesh=new Mesh{name=original.name+" — pose temporal",indexFormat=original.indexFormat};mesh.vertices=source;mesh.normals=normals;
                if(original.HasVertexAttribute(VertexAttribute.TexCoord0))using(var uv=new NativeArray<Vector2>(count,Allocator.Temp)){item.GetUVs(0,uv);mesh.uv=uv.ToArray();}
                mesh.subMeshCount=item.subMeshCount;
                for(int i=0;i<item.subMeshCount;i++)using(var indices=new NativeArray<int>(item.GetSubMesh(i).indexCount,Allocator.Temp))
                {item.GetIndices(indices,i);mesh.SetIndices(indices.ToArray(),item.GetSubMesh(i).topology,i);}
            }
            filter.sharedMesh=mesh;changed=new Vector3[source.Length];changedNormals=new Vector3[source.Length];
            toRoot=root.worldToLocalMatrix*filter.transform.localToWorldMatrix;fromRoot=toRoot.inverse;
            bottom=bounds.min.y-Stage.y;height=bounds.size.y;width=bounds.size.x;length=bounds.size.z;centerZ=bounds.center.z-Stage.z;
        }
        public void Pose(float time)
        {
            float phase=time*Mathf.PI*2f;
            for(int i=0;i<source.Length;i++)
            {
                Vector3 p=toRoot.MultiplyPoint3x4(source[i]),normal=toRoot.MultiplyVector(normals[i]).normalized;
                float u=(p.y-bottom)/height;
                if(kind>=5)
                {
                    float front=(p.z-centerZ)/Mathf.Max(.01f,length);
                    float head=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.06f,.28f,front))*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.32f,.58f,u));
                    float nod=8f+10f*Mathf.Sin(phase*.5f);
                    Rotate(ref p,ref normal,new Vector3(0,bottom+height*.62f,centerZ+length*.18f),Quaternion.Euler(nod,Mathf.Sin(phase*.5f)*4f,0),head);
                    float tail=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.24f,-.42f,front))*Mathf.Clamp01((u-.25f)*3f);
                    p.x+=Mathf.Sin(phase*1.5f)*height*.08f*tail;
                    float leg=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.14f,.37f,u));
                    float sign=(p.x>0?1f:-1f)*(front>0?1f:-1f);
                    Rotate(ref p,ref normal,new Vector3(p.x,bottom+height*.32f,p.z),Quaternion.Euler(Mathf.Sin(phase*1.25f)*sign*14f,0,0),leg);
                }
                else
                {
                    float head=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.70f,.82f,u));
                    Rotate(ref p,ref normal,new Vector3(0,bottom+height*.75f,0),Quaternion.Euler(Mathf.Sin(phase*.5f)*3f,Mathf.Sin(phase*.25f)*8f,0),head);
                    float arm=Mathf.SmoothStep(0,1,Mathf.InverseLerp(width*(kind<2?.12f:.24f),width*(kind<2?.24f:.38f),Mathf.Abs(p.x)))*Mathf.Clamp01((u-.16f)*14f)*Mathf.Clamp01((.77f-u)*18f);
                    float carry=Mathf.SmoothStep(0,1,Mathf.Clamp01((time-1.3f)*1.6f));
                    float reach=kind==3?(30f+25f*Mathf.Sin(phase*.5f)):kind==2?(38f+8f*Mathf.Sin(phase)):62f*carry;
                    float shoulder=width*(kind<2?.15f:.24f);
                    float lower=kind<2?-Mathf.Sign(p.x)*75f:0f;
                    Rotate(ref p,ref normal,new Vector3(Mathf.Sign(p.x)*shoulder,bottom+height*.70f,0),Quaternion.Euler(-reach,0,lower+Mathf.Sign(p.x)*Mathf.Sin(phase)*5f),arm);
                    if(kind<2)
                    {
                        float walking=(1f-carry)+Mathf.Clamp01((time-6.7f)*2f);
                        float leg=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.12f,.29f,u));
                        Rotate(ref p,ref normal,new Vector3(p.x,bottom+height*.24f,0),Quaternion.Euler(Mathf.Sin(phase)*Mathf.Sign(p.x)*18f*walking,0,0),leg);
                    }
                }
                changed[i]=fromRoot.MultiplyPoint3x4(p);changedNormals[i]=fromRoot.MultiplyVector(normal).normalized;
            }
            mesh.vertices=changed;mesh.normals=changedNormals;mesh.RecalculateBounds();
        }
        private static void Rotate(ref Vector3 p,ref Vector3 n,Vector3 pivot,Quaternion rotation,float weight)
        {p=Vector3.Lerp(p,pivot+rotation*(p-pivot),weight);n=Vector3.Lerp(n,rotation*n,weight).normalized;}
        public void Dispose(){if(mesh!=null)Object.DestroyImmediate(mesh);}
    }
}
#endif
