using FS_LevelEditor.UI_Related;
using HarmonyLib;
using UnityEngine;

namespace FS_LevelEditor.Editor.UI
{

    public class EditorObjectsToBuildUI : MonoBehaviour
    {
        public static EditorObjectsToBuildUI Instance;

        public GameObject root;

        public GameObject categoryButtonsParent;
        float currentCategoryButtonXPos, currentCategoryButtonYPos;
        bool categoryButtonsAreHidden = false;

        // For the objects to build buttons.
        public GameObject objectsToBuildMainParent;
        List<GameObject> objectsToBuildParentsByCategories = new();
        List<List<GameObject>> objectsToBuildGrids = new();
        static readonly Dictionary<LE_Object.ObjectType, Texture> iconCache = new();

        List<GameObject> allActiveSwatches = new();

        UIButtonPatcher previousGridButton, nextGridButton;

        int currentCategoryID;
        int currentGridID;

        public static void Create(Transform editorUIParent)
        {
            GameObject root = new GameObject("ObjectsToBuildUI");
            root.transform.parent = editorUIParent;
            root.transform.localPosition = Vector3.zero;
            root.transform.localScale = Vector3.one;

            root.AddComponent<EditorObjectsToBuildUI>();
        }

        void Awake()
        {
            Instance = this;
            root = gameObject;

            CreateObjectsCategories();
            CreateObjectsBackground();
            CreateALLOfTheObjectsButtons();

            CreatePreviousGridButton();
            CreateNextGridButton();
        }

        void Start()
        {
            Invoke("ForceEnableFirstCategory", 0.1f);
        }

        void OnDestroy()
        {
            objectsToBuildParentsByCategories.Clear();
            objectsToBuildGrids.ForEach(x => x.Clear());
            objectsToBuildGrids.Clear();
            allActiveSwatches.Clear();

            objectsToBuildParentsByCategories = null;
            objectsToBuildGrids.ForEach(x => x = null);
            objectsToBuildGrids = null;
            allActiveSwatches = null;
        }

        #region Create UI
        void ForceEnableFirstCategory()
        {
            // Set up the first category and grid
            EditorController.Instance.ChangeCategory(0);
            ChangeCategory(0);

            // Select the first object (GROUND) by default
            SelectObjToBuild(0);

            // Optionally, trigger the button click if you want the selection logic to run
            GameObject firstGrid = objectsToBuildGrids[0][0];
            UIButtonPatcher firstButton = firstGrid.transform.GetChild(0).GetComponent<UIButtonPatcher>();
            firstButton.OnClick();
        }

        void CreateObjectsCategories()
        {
            // Setup the category buttons parent and add a panel to it so I can modify the alpha of the whole buttons inside of it with just one panel.
            categoryButtonsParent = new GameObject("CategoryButtons");
            categoryButtonsParent.transform.parent = transform;
            categoryButtonsParent.transform.localPosition = Vector3.zero;
            categoryButtonsParent.transform.localScale = Vector3.one;
            categoryButtonsParent.layer = LayerMask.NameToLayer("2D GUI");
            categoryButtonsParent.AddComponent<UIPanel>();

            currentCategoryButtonXPos = -800f;
            currentCategoryButtonYPos = 450f;
            for (int i = 0; i < EditorController.Instance.categoriesNames.Count; i++)
            {
                string categoryName = EditorController.Instance.categoriesNames[i];
                string categoryLocKey = "category." + categoryName;
                string tabButtonTextToSet = categoryLocKey;
                if (!Loc.HasKey(categoryLocKey)) // In case the localization key doesn't exist, use the "original" category name instead.
                {
                    tabButtonTextToSet = categoryName;
                }

                Vector3 buttonPosition = new Vector3(currentCategoryButtonXPos, currentCategoryButtonYPos, 0f);

                UITogglePatcher categoryButton = NGUI_Utils.CreateTabToggle(categoryButtonsParent.transform, buttonPosition, tabButtonTextToSet);
                categoryButton.name = $"{categoryName}_Button";
                // The toggle is set to false by default.

                // It seems it's a bug, I need to create a copy of 'i'. Otherwise ALL of the toggles will end using the same value.
                int index = i;
                categoryButton.onClick += (state) => EditorController.Instance.ChangeCategory(index);
                categoryButton.onClick += (state) => ChangeCategory(index);

                currentCategoryButtonXPos += 250f;
                if (currentCategoryButtonXPos >= 700f)
                {
                    currentCategoryButtonXPos = -800f;
                    currentCategoryButtonYPos -= 75f;
                }
            }

            categoryButtonsParent.transform.GetChild(0).GetComponent<UITogglePatcher>().toggle.Set(true);
        }

        void CreateObjectsBackground()
        {
            objectsToBuildMainParent = new GameObject("CategoryObjectsButtons");
            objectsToBuildMainParent.transform.parent = transform;
            objectsToBuildMainParent.transform.localPosition = new Vector3(0f, 330f, 0f);
            objectsToBuildMainParent.transform.localScale = Vector3.one;
            objectsToBuildMainParent.layer = LayerMask.NameToLayer("2D GUI");
            objectsToBuildMainParent.AddComponent<UIPanel>();

            UISprite bgSprite = objectsToBuildMainParent.AddComponent<UISprite>();
            bgSprite.atlas = NGUI_Utils.UITexturesAtlas;
            bgSprite.spriteName = "Square_Border_Beveled_HighOpacity";
            bgSprite.type = UIBasicSprite.Type.Sliced;
            bgSprite.color = new Color(0.218f, 0.6464f, 0.6509f, 1f);
            bgSprite.width = 1850;
            bgSprite.height = 150;

            BoxCollider collider = objectsToBuildMainParent.AddComponent<BoxCollider>();
            collider.size = new Vector3(1800f, 150f, 1f);
        }
        void CreateALLOfTheObjectsButtons()
        {
            for (int i = 0; i < EditorController.Instance.categoriesNames.Count; i++)
            {
                GameObject createdButtonsParent = CreateObjectsForCategory(i);

                // Only enable the very first category.
                createdButtonsParent.SetActive(i == 0);
            }
        }
        GameObject CreateObjectsForCategory(int categoryID)
        {
            GameObject categoryObjectsBtnParent = new GameObject(EditorController.Instance.categoriesNames[categoryID]);
            categoryObjectsBtnParent.transform.parent = objectsToBuildMainParent.transform;
            categoryObjectsBtnParent.transform.localPosition = Vector3.zero;
            categoryObjectsBtnParent.transform.localScale = Vector3.one;

            List<GameObject> grids = new();
            Transform currentGrid = null;
            UITable currentGridTable = null;
            for (int i = 0; i < EditorController.Instance.allCategoriesObjectsSorted[categoryID].Count; i++)
            {
                // Create a new grid.
                if (i % 12 == 0 || i == 0)
                {
                    currentGrid = new GameObject("Grid " + i).transform;
                    currentGrid.parent = categoryObjectsBtnParent.transform;
                    currentGrid.localScale = Vector3.one;
                    currentGrid.gameObject.SetActive(i == 0); // Only enable the first grid by default.

                    currentGridTable = currentGrid.gameObject.AddComponent<UITable>();
                    currentGridTable.cellAlignment = UIWidget.Pivot.Center;
                    currentGridTable.pivot = UIWidget.Pivot.Left;
                    currentGridTable.padding = new Vector2(8f, 12.04f);

                    currentGrid.localPosition = new Vector3(-870f, 0f, 0f);

                    grids.Add(currentGrid.gameObject);
                }


                var objectInfo = EditorController.Instance.allCategoriesObjectsSorted[categoryID].ToList()[i];
                LE_Object.ObjectType? objectType = objectInfo.Key;
                string objectLocKey = "object." + objectType.ToString();

                var button = NGUI_Utils.CreateColorButton(currentGrid, Vector3.zero, objectLocKey);
                button.name = objectType.ToString();

                //create icons
                var iconTex = GetObjectIcon(objectType.Value);
                if (iconTex != null)
                {
                    var iconSprite = button.gameObject.AddComponent<UITexture>();
                    iconSprite.mainTexture = iconTex;
                    iconSprite.shader = Shader.Find("Unlit/Transparent Colored");
                    iconSprite.type = UIBasicSprite.Type.Simple;
                    iconSprite.depth = 11;
                }

                button.onClick += () => EditorController.Instance.SelectObjectToBuild(objectType);
                int buttonChildID = i;
                button.onClick += () => SelectObjToBuild(buttonChildID % 12);

                button.transform.localScale = Vector3.one * 0.8f;
                AccessTools.Field(typeof(UIButtonScale), "mScale").SetValue(button.GetComponent<UIButtonScale>(), Vector3.one * 0.8f);

                allActiveSwatches.Add(button.gameObject.GetChild("ActiveSwatch"));

                if (i % 12 == 0 || i == 0) currentGridTable.Reposition(); // Reposition if in this iteration we created a grid.
            }

            objectsToBuildParentsByCategories.Add(categoryObjectsBtnParent);
            objectsToBuildGrids.Add(grids);



            return categoryObjectsBtnParent;
        }

        void CreatePreviousGridButton()
        {
            previousGridButton = NGUI_Utils.CreateButton(objectsToBuildMainParent.transform, new Vector3(-892, 0), new Vector3Int(50, 128, 0), "<");
            previousGridButton.gameObject.RemoveComponent<UIButtonScale>();
            previousGridButton.buttonSprite.depth = 1;
            previousGridButton.onClick += PreviousGridPage;
        }
        void CreateNextGridButton()
        {
            nextGridButton = NGUI_Utils.CreateButton(objectsToBuildMainParent.transform, new Vector3(892, 0), new Vector3Int(50, 128, 0), ">");
            nextGridButton.gameObject.RemoveComponent<UIButtonScale>();
            nextGridButton.buttonSprite.depth = 1;
            nextGridButton.onClick += NextGridPage;
        }
        #endregion


        public void ChangeCategory(int categoryID)
        {
            currentCategoryID = categoryID;

            foreach (var parent in objectsToBuildParentsByCategories)
            {
                parent.SetActive(false);
            }

            objectsToBuildParentsByCategories[categoryID].SetActive(true);

            SetCurrentSelectedCategoryGrid(0);

            // Do NOT select the first button here either.
        }
        public void SelectObjToBuild(int buttonID)
        {
            allActiveSwatches.ForEach(swatch => swatch.SetActive(false));

            GameObject currentGrid = objectsToBuildGrids[currentCategoryID][currentGridID];
            GameObject newSelectedButton = currentGrid.transform.GetChild(buttonID).gameObject;
            newSelectedButton.GetChild("ActiveSwatch").SetActive(true);
        }

        void PreviousGridPage()
        {
            if (currentGridID > 0)
            {
                SetCurrentSelectedCategoryGrid(currentGridID - 1);
            }
        }
        void NextGridPage()
        {
            if (currentGridID < objectsToBuildGrids[currentCategoryID].Count - 1)
            {
                SetCurrentSelectedCategoryGrid(currentGridID + 1);
            }
        }
        void SetCurrentSelectedCategoryGrid(int gridIndex)
        {
            currentGridID = gridIndex;

            objectsToBuildGrids[currentCategoryID].ForEach(grid => grid.SetActive(false));
            objectsToBuildGrids[currentCategoryID][gridIndex].SetActive(true);

            // Do NOT call SelectObjToBuild(0) or trigger any button click here.
            // This prevents the tick from appearing on the first object by default.

            UpdatePreviousAndNextGridButtonsState();
        }
        void UpdatePreviousAndNextGridButtonsState()
        {
            if (objectsToBuildGrids[currentCategoryID].Count == 1)
            {
                previousGridButton.gameObject.SetActive(false);
                nextGridButton.gameObject.SetActive(false);
            }
            else if (objectsToBuildGrids[currentCategoryID].Count > 1)
            {
                previousGridButton.gameObject.SetActive(true);
                nextGridButton.gameObject.SetActive(true);

                previousGridButton.button.isEnabled = currentGridID > 0;
                nextGridButton.button.isEnabled = currentGridID < objectsToBuildGrids[currentCategoryID].Count - 1;
            }
        }

        public void HideOrShowCategoryButtons()
        {
            categoryButtonsAreHidden = !categoryButtonsAreHidden;
            var audioSource = AccessTools.Field(typeof(InGameUIManager), "m_uiAudioSource").GetValue(InGameUIManager.Instance) as AudioSource;

            if (categoryButtonsAreHidden)
            {
                TweenAlpha.Begin(categoryButtonsParent, 0.2f, 0f);
                TweenPosition.Begin(objectsToBuildMainParent, 0.2f, new Vector3(0f, 410f, 0f));
                audioSource.PlayOneShot(InGameUIManager.Instance.hideHUDSound);
            }
            else
            {
                TweenAlpha.Begin(categoryButtonsParent, 0.2f, 1f);
                TweenPosition.Begin(objectsToBuildMainParent, 0.2f, new Vector3(0f, 330f, 0f));
                audioSource.PlayOneShot(InGameUIManager.Instance.showHUDSound);
            }
        }
        static Texture GetObjectIcon(LE_Object.ObjectType objectType)
        {
            if (!iconCache.TryGetValue(objectType, out var tex) || tex == null)
            {
                // Do NOT throw the generic LoadAsset error, instead, if no icon can be found, throw a more specific error.
                tex = AssetBundleLoader.LoadAsset<Texture>(objectType.ToString(), "leveleditoricons", false);
                if (!tex && objectType == LE_Object.ObjectType.WORLD_PORTAL) tex = CreateWorldPortalIcon(); // No icon in the bundle for it.
                if (tex)
                    iconCache[objectType] = tex;
                else
                    Logger.Error($"Couldn't find the icon for object of type: {objectType}", true);
            }
            return tex;
        }

        // A simple ring so the world portal has a button icon without touching the icons bundle.
        static Texture CreateWorldPortalIcon()
        {
            const int size = 128;
            Texture2D icon = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // An upright rounded opening: ring + dark inside.
                    float nx = (x - size / 2f) / (size * 0.28f);
                    float ny = (y - size / 2f) / (size * 0.42f);
                    float d = nx * nx + ny * ny;
                    Color c = Color.clear;
                    if (d < 1f) c = new Color(0.03f, 0.1f, 0.14f, 1f);
                    if (d > 0.72f && d < 1f) c = new Color(0.2f, 0.9f, 1f, 1f);
                    icon.SetPixel(x, y, c);
                }
            }
            icon.Apply();
            icon.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return icon;
        }
    }
}
