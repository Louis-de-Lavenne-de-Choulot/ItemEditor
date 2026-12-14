using CustomItemEditorAttributes;
using Microsoft.Win32;
using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using System.Xml.Linq;

namespace ItemEditor
{
    public class VarMapper
    {
        public int ID { get; set; }
        private string? _name { get; set; }
        public string? VarName { get => RequiredB != null ? (_name ?? "") + " *" : _name; set => _name = value ?? ""; }
        public object? VarValue { get; set; }
        public string? RegexVarValue
        {
            get
            {
                var culture = CultureInfo.InvariantCulture;
                return VarValue switch
                {
                    decimal d => d.ToString(culture),
                    double d => d.ToString(culture),
                    float f => f.ToString(culture),
                    int i => i.ToString(culture),
                    long l => l.ToString(culture),
                    short s => s.ToString(culture),
                    byte b => b.ToString(culture),
                    null => null,
                    _ => VarValue.ToString()
                };
            }
        }
        public object? VarRealValue { get; set; }
        public object? VarRealName { get; set; }
        public object? VarType { get; set; }
        public int Reference { get; set; }
        public string RemoveButton { get; set; }
        public object? SecretVal { get; set; }
        public ICollection<object> selectionIndexes { get; set; }
        public ICollection<string> SelectionOptions { get; set; }
        public bool Editable { get; set; } = false;
        public bool Secret { get; set; } = false;
        public Action<object, RoutedEventArgs>? EditFunc { get; set; }
        public string? Required { get; set; }
        public RegularExpressionAttribute? RequiredRegex { get; set; }
        public string RequiredErrorDescriptor { get; set; }
        private RequiredAttribute? _required { get; set; }
        public RequiredAttribute? RequiredB
        {
            get => _required;
            set
            {
                Required = "#FF000000";
                _required = value;
            }
        }
        public string Last { get; set; } = "";
        public bool LastB
        {
            get => Last != "";
            set => Last = value ? "Y" : "";
        }
        public Visibility DropdownVisibility { get; set; } = Visibility.Collapsed;
        public string SelectionFilter { get; set; } = "";
        public VarMapper()
        {
            LastB = false;
            RequiredB = null;
            Reference = 0;
            RemoveButton = string.Empty;
            selectionIndexes = [];
            SelectionOptions = [];
        }
    }

    public class PrimaryStringWrapper
    {
        [CustomDescription("Entre votre texte")]
        public required string TextField { get; set; }
    }

    /// <summary>
    /// Logique d'interaction pour ItemEditorPage.xaml
    /// </summary>
    public partial class ItemEditorPage : Page
    {
        private readonly ObservableCollection<VarMapper> firstElmMapper = [];
        private readonly Dictionary<string, Func<object, object?>> bindingFunctions = [];
        private readonly Dictionary<string, Dictionary<object, string>> nestedResult = [];
        private object firstElm;
        bool isEnumWithFlag = false;
        private readonly Action? end;
        private string tempPropertyName = "";
        private int countVarMappersPerInstance = 0;
        private static CultureInfo culture = CultureInfo.InvariantCulture;
        private readonly Dictionary<Type, Func<object, (object, bool)>> TypeValidator = new()
        {
            {typeof(bool), s => {return (s, true); } },
            {typeof(string), s => {return (s, true); } },
            {typeof(decimal), s => {
                s = s?.ToString()?.Replace(",", ".") ?? "";
                return Regex.IsMatch(s.ToString() ?? "", "^[0-9]+(\\.[0-9]+)?$") ? ((object, bool))(s, true) : ((object, bool))(s, false); } },
            {typeof(double), s => {
                s = s?.ToString()?.Replace(",", ".") ?? "";
                return Regex.IsMatch(s.ToString() ?? "", "^[0-9]+(\\.[0-9]+)?$")  ? ((object, bool))(s, true) : ((object, bool))(s, false); } },
            {typeof(float), s => {
                s = s?.ToString()?.Replace(",", ".") ?? "";
                return Regex.IsMatch(s.ToString() ?? "", "^[0-9]+(\\.[0-9]+)?$")   ? ((object, bool))(s, true) : ((object, bool))(s, false); } },
            {typeof(int), s => {return (s, int.TryParse(s.ToString(),  out _) ); } },
            {typeof(long), s => {return (s, long.TryParse(s.ToString(), out _) ); } }
        };

        private static async Task<object?> AwaitFuncResult(Func<object, object?> func, object arg)
        {
            object? result = func.Invoke(arg);
            if (result is Task task)
            {
                await task.ConfigureAwait(false);
                var taskType = task.GetType();
                if (taskType.IsGenericType)
                {
                    return taskType.GetProperty("Result")?.GetValue(task);
                }
                return null;
            }
            return result;
        }

        private static async Task<object> GetAsyncResult(Task task)
        {
            await task.ConfigureAwait(false);
            var type = task.GetType();
            return type.GetProperty("Result")?.GetValue(task) ?? new List<string>();
        }

        public ItemEditorPage(object firstElm, Dictionary<string, Func<object, object?>> bindingFunctions, string pageTitle = "", Action? end = null)
        {
            InitializeComponent();
            PageTitle.Text = pageTitle;
            this.bindingFunctions = bindingFunctions;
            this.firstElm = firstElm;
            this.end = end;

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            Application.Current.Exit += OnExit;
            ApplyTheme(IsSystemDarkTheme());

            this.Loaded += async (s, e) => await InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            if (firstElmMapper.Count > 0) return;

            try
            {
                if (bindingFunctions.TryGetValue("setSaveButtonText", out var btnTxtFunc))
                {
                    object? res = await AwaitFuncResult(btnTxtFunc, "Sauvegarder");
                    SaveButton.Content = (res as string) ?? "Sauvegarder";
                }

                Type tp = firstElm.GetType().IsGenericType ? firstElm.GetType().GetGenericTypeDefinition() : typeof(string);
                object[] attrs;

                if (firstElm.GetType().IsGenericType && (tp == typeof(ICollection) || tp == typeof(IList) || tp == typeof(List<>)))
                {
                    Type innerType = firstElm.GetType().GetGenericArguments()[0];
                    attrs = innerType.GetCustomAttributes(true);
                    await PopulateMappersICollectionAsync();
                }
                else
                {
                    attrs = firstElm.GetType().GetCustomAttributes(true);
                    await PopulateMappersClassAsync();
                }

                foreach (object attr in attrs)
                {
                    if (attr is CustomDescriptionAttribute descriptionAttribute)
                    {
                        PageTitle.Text = descriptionAttribute.Description;
                    }
                    if (attr is FlagsAttribute flagsAttribute)
                    {
                        isEnumWithFlag = true;
                    }
                }

                BindItemsControl();
            }
            catch
            {
                // ignored
            }
        }

        private void OnExit(object sender, ExitEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General)
            {
                Dispatcher.BeginInvoke(() => ApplyTheme(IsSystemDarkTheme()));
            }
        }

        private static bool IsSystemDarkTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                var value = key?.GetValue("AppsUseLightTheme");
                return value is int intValue && intValue == 0;
            }
            catch
            {
                return false;
            }
        }

        private void ApplyTheme(bool isDarkTheme)
        {
            var themeDict = Resources.MergedDictionaries.FirstOrDefault(d =>
                d.Source?.ToString().Contains("Theme") == true);

            if (themeDict != null)
            {
                Resources.MergedDictionaries.Remove(themeDict);
            }

            var targetTheme = isDarkTheme ? "DarkTheme" : "LightTheme";
            var themeResources = (ResourceDictionary)Resources[targetTheme];

            foreach (var key in themeResources.Keys)
            {
                Resources[key] = themeResources[key];
            }
        }

        public void SwitchTheme(bool toDarkTheme)
        {
            ApplyTheme(toDarkTheme);
        }

        private async Task PopulateMappersICollectionAsync()
        {
            AddEntry.Tag = "Button";
            IList ICollectionObjs = (IList)firstElm;
            Type innerType = firstElm.GetType().GetGenericArguments()[0];

            if (innerType.Name == "String")
            {
                ICollectionObjs = ((List<string>)ICollectionObjs).Select(s => new PrimaryStringWrapper() { TextField = s }).ToList();
                firstElm = ICollectionObjs;
                innerType = typeof(PrimaryStringWrapper);
                bindingFunctions["postProcessingFunction"] = UnWrapStringWrapper;
            }

            if (ICollectionObjs.Count == 0)
            {
                try
                {
                    object? instance = Activator.CreateInstance(innerType);
                    _ = ICollectionObjs.Add(instance ?? throw new Exception());
                    firstElm = ICollectionObjs;
                }
                catch { }
            }

            int count = 0;
            foreach (object? obj in ICollectionObjs)
            {
                countVarMappersPerInstance = 0;
                await AddToMapperAsync(obj, count);
                firstElmMapper[^1].RemoveButton = "Button";
                count++;
            }
        }

        private object UnWrapStringWrapper(object? obj)
        {
            if (obj is IList<PrimaryStringWrapper> wrapper)
            {
                return wrapper.Select(w => w.TextField).ToList();
            }
            return obj ?? "";
        }

        private async Task PopulateMappersClassAsync()
        {
            await AddToMapperAsync(firstElm, -1);
        }

        private async Task AddToMapperAsync(object? obj, int index)
        {
            MemberInfo[] clientMethods = obj?.GetType().GetMembers(BindingFlags.Public | BindingFlags.Static) ?? [];
            PropertyInfo[] clientProperties = obj?.GetType().GetProperties() ?? [];
            await AddToMapperLoopAsync(obj, index, clientMethods);
            await AddToMapperLoopAsync(obj, index, clientProperties);
        }

        private async Task AddToMapperLoopAsync(object? obj, int index, dynamic props)
        {
            bool propsIsMember = props.GetType() == typeof(MemberInfo[]);
            foreach (dynamic prop in props)
            {
                VarMapper varMapper = new()
                {
                    Reference = index,
                    VarRealName = prop.Name,
                    VarValue = propsIsMember ? false : prop.GetValue(obj) ?? "",
                    SecretVal = propsIsMember ? false : prop.GetValue(obj) ?? "",
                    ID = firstElmMapper.Count
                };
                long selectionDefault = 0;
                string selectionVariables = "";
                object[] attrs = prop.GetCustomAttributes(true);
                foreach (object attr in attrs)
                {
                    switch (attr)
                    {
                        case CustomDescriptionAttribute att: varMapper.VarName = att.Description; break;
                        case DefaultStateAttribute att:
                            Type def = att.DefaultState.GetType();
                            if (varMapper.VarValue == null ||
                                (varMapper.VarValue is string && string.IsNullOrEmpty(varMapper.VarValue as string)) ||
                                (varMapper.VarValue is not string && varMapper.VarValue is not int &&
                                varMapper.VarValue == Activator.CreateInstance(varMapper.VarValue?.GetType() ?? typeof(string))))
                            {
                                varMapper.VarValue = att.DefaultState;
                                varMapper.SecretVal = att.DefaultState;
                            }
                            try
                            {
                                selectionDefault = Convert.ToInt64(att.DefaultState);
                            }
                            catch { }
                            break;
                        case CustomSelectionAttribute att: selectionVariables = att.DefaultType; break;
                        case EditableAttribute att: varMapper.Editable = att.AllowEdit; break;
                        case BrowsableAttribute: varMapper.VarType = "FolderSelection"; break;
                        case FileExtensionsAttribute: varMapper.VarType = "FileSelection"; break;
                        case RequiredAttribute att: varMapper.RequiredB = att; break;
                        case RegularExpressionAttribute att: varMapper.RequiredRegex = att; break;
                        case ObfuscationAttribute obf: varMapper.Secret = true; break;
                        case CustomImporterAttribute att:
                            firstElmMapper.Add(new VarMapper
                            {
                                ID = firstElmMapper.Count + 1,
                                Reference = index,
                                VarType = "Importer",
                                VarName = att.Description,
                                SelectionOptions = att.ApplyTo.Cast<string>().ToList(),
                                VarRealName = firstElmMapper.Count + 1,
                                VarValue = firstElmMapper.Count
                            });
                            break;
                        default:
                            break;
                    }
                }

                string namespaceStr = propsIsMember ? "System" : prop.PropertyType.Namespace ?? "System";
                Type tp = propsIsMember ? prop.DeclaringType : prop.PropertyType.IsGenericType ? prop.PropertyType.GetGenericTypeDefinition() : typeof(string);

                if (varMapper.VarName != null)
                {
                    if (propsIsMember || prop.PropertyType == typeof(bool))
                    {
                        if (propsIsMember)
                        {
                            Enum.TryParse(prop.DeclaringType, prop.Name, out dynamic res);
                            if (obj?.GetType().GetCustomAttribute<FlagsAttribute>() != null)
                            {
                                varMapper.VarValue = ((Enum)firstElm).HasFlag(res);
                                varMapper.VarRealValue = (int)res;
                            }
                        }
                        varMapper.VarType = "Boolean";
                    }
                    else if (selectionVariables != "" && bindingFunctions.TryGetValue(selectionVariables, out var fetchFunc))
                    {
                        object? resultObj = await AwaitFuncResult(fetchFunc, firstElm) ?? new List<string>();
                        IList tempList = resultObj as IList ?? new List<object>();

                        Dictionary<object, string>? dic = [];
                        if (!nestedResult.TryGetValue(fetchFunc.Method.Name, out dic))
                        {
                            dic = [];
                            for (int i = 0; i < tempList.Count; i++)
                            {
                                object key = tempList[i] ?? "";
                                if (dic.ContainsKey(key)) continue;
                                dic.Add(key, key?.ToString() ?? "ERR NO TEXT");
                            }
                            nestedResult[fetchFunc.Method.Name] = dic;
                        }

                        varMapper.VarType = "Selection";
                        List<object> keys = dic.Keys.ToList();
                        List<string> values = dic.Values.ToList();

                        if (varMapper.Editable)
                        {
                            keys.Insert(0, -1);
                            values.Insert(0, "< Ajouter/Modifier >");
                        }
                        keys.Insert(0, -2);
                        values.Insert(0, "Aucune");

                        bool selectedF = bindingFunctions.TryGetValue(varMapper.VarRealName + "_selected_selector_value", out var selectedFunc);
                        KeyValuePair<object, object> kvp = new(values, varMapper.VarValue);

                        long indx = 0;
                        if (selectedF)
                        {
                            object? funcResult = await AwaitFuncResult(selectedFunc, kvp);
                            indx = (long?)funcResult ?? 0;
                        }
                        else
                            indx = values.IndexOf(varMapper.VarValue?.ToString() ?? "");

                        Type? innerType = keys.Count > 1 ? keys[1]?.GetType() ?? null : null;
                        if (indx == -1 && varMapper.VarValue != null && innerType != null)
                        {
                            if (varMapper.VarValue.GetType() == innerType)
                            {
                                keys.Add(varMapper.VarValue);
                                values.Add(varMapper.VarValue.ToString() ?? "");
                            }
                            else if ((innerType == typeof(int) || innerType == typeof(double) || innerType == typeof(long)) && varMapper.VarValue.GetType() == typeof(string) && varMapper.VarValue != "")
                            {
                                indx = keys.Count;
                                keys.Add(keys.Count);
                                values.Add(varMapper.VarValue.ToString() ?? "");
                            }
                            else if (!varMapper.VarValue.GetType().Namespace?.StartsWith("System") ?? false)
                            {
                                indx = (long?)varMapper.VarValue.GetType().GetProperties().FirstOrDefault(x => x.GetCustomAttribute(typeof(KeyAttribute), false) != null)?.GetValue(varMapper.VarValue) ?? -1;
                                object? val = null;
                                try
                                {
                                    val = keys[(Index)indx];
                                }
                                catch { }
                                if (val == null)
                                {
                                    keys.Add(varMapper.VarValue);
                                    values.Add((string?)varMapper.VarValue.GetType().GetProperties().FirstOrDefault(x => x.PropertyType == typeof(string))?.GetValue(varMapper.VarValue) ?? "");
                                }
                            }
                            else
                            {
                                PropertyInfo[] k = props;
                                var existing = k.FirstOrDefault(p => p.GetCustomAttribute(typeof(KeyAttribute), false) != null);
                                if (existing is not null)
                                {
                                    try
                                    {
                                        object? instance = Activator.CreateInstance(innerType);
                                        PropertyInfo[] selectedProps = innerType.GetProperties() ?? [];
                                        bool foundIDProp = false;
                                        bool foundDescProp = false;
                                        foreach (dynamic selectedProp in selectedProps)
                                        {
                                            object[] selectedAttrs = selectedProp.GetCustomAttributes(true);
                                            foreach (object attr in selectedAttrs)
                                            {
                                                switch (attr)
                                                {
                                                    case KeyAttribute:
                                                        selectedProp.SetValue(instance, Convert.ChangeType(existing.GetValue(obj), selectedProp.PropertyType, culture));
                                                        foundIDProp = true;
                                                        break;
                                                    case CustomDescriptionAttribute att:
                                                        if (selectedProp.PropertyType == typeof(string))
                                                        {
                                                            selectedProp.SetValue(instance, varMapper.VarValue.ToString());
                                                            foundDescProp = true;
                                                        }
                                                        break;
                                                    default:
                                                        break;
                                                }
                                            }
                                        }
                                        if (instance is not null && foundIDProp && foundDescProp)
                                        {
                                            indx = keys.Count;
                                            keys.Add(instance);
                                            values.Add(varMapper.VarValue.ToString() ?? "");
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }

                        varMapper.VarValue = indx == -1 ? selectionDefault.ToString() : indx.ToString();
                        varMapper.SecretVal = indx == -1 ? selectionDefault.ToString() : indx.ToString();

                        varMapper.selectionIndexes = keys;
                        varMapper.SelectionOptions = values;
                    }
                    else if (varMapper.VarType?.ToString() == "FolderSelection")
                    {
                        varMapper.EditFunc = FolderSelectButton_Click;
                    }
                    else if (varMapper.VarType?.ToString() == "FileSelection")
                    {
                        varMapper.EditFunc = FileSelectButton_Click;
                    }
                    else if (!namespaceStr.StartsWith("System") || (prop.PropertyType.IsGenericType && (tp == typeof(ICollection<>) || tp == typeof(IList<>) || tp == typeof(List<>) || tp == typeof(IDictionary<,>) || tp == typeof(Dictionary<,>))))
                    {
                        varMapper.VarType = "Button";
                        varMapper.EditFunc = AddICollectionButton_Click;
                    }

                    firstElmMapper.Add(varMapper);
                    countVarMappersPerInstance++;
                }
            }

            if (firstElmMapper.Count > 0)
            {
                firstElmMapper[^1].LastB = true;
            }
        }

        private void BindItemsControl()
        {
            ClientControl.ItemsSource = firstElmMapper;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            NavigationService.GoBack();
        }

        private async void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            bool validIteration = true;
            Type tp = firstElm.GetType().IsGenericType ? firstElm.GetType().GetGenericTypeDefinition() : typeof(string);
            if (firstElm.GetType().IsGenericType && (tp == typeof(ICollection) || tp == typeof(IList) || tp == typeof(List<>) || tp == typeof(IDictionary<,>) || tp == typeof(Dictionary<,>)))
            {
                IList ICollectionObjs = (IList)firstElm;
                int count = 0;
                int countIter = 0;
                int invalidPerIter = 0;
                foreach (VarMapper mapper in firstElmMapper)
                {
                    countIter++;
                    int countCopy = count;
                    if (countIter == countVarMappersPerInstance)
                    {
                        if (invalidPerIter == countVarMappersPerInstance)
                        {
                            ICollectionObjs?.RemoveAt(count);
                            count--;
                        }
                        invalidPerIter = 0;
                        count++;
                        countIter = 0;
                    }
                    mapper.Required = "#FF000000";
                    if (mapper == null || mapper.VarType?.ToString() == "Importer")
                    {
                        continue;
                    }

                    object? obj = ICollectionObjs?[countCopy];
                    PropertyInfo? property = obj?.GetType().GetProperty(mapper.VarRealName?.ToString() ?? "");
                    if (mapper.VarValue == null || (mapper.VarValue is string && string.IsNullOrEmpty(mapper.VarValue as string)) || (mapper.VarValue is not string && mapper.VarValue is not int && mapper.VarValue == Activator.CreateInstance(mapper.VarValue?.GetType() ?? typeof(string))))
                    {
                        invalidPerIter++;
                        if ((mapper.RequiredB != null && (string)(mapper.VarType ?? "") != "Button") || (mapper.RequiredB != null && property?.GetValue(firstElm) == null))
                        {
                            mapper.RequiredErrorDescriptor = mapper.RequiredB.ErrorMessage ?? "Obligatoire";
                            mapper.Required = "#FFE41212";
                            validIteration = false;
                        }
                        continue;
                    }

                    if (mapper.RequiredRegex != null && !mapper.RequiredRegex.IsValid(mapper.RegexVarValue))
                    {
                        mapper.RequiredErrorDescriptor = mapper.RequiredRegex.ErrorMessage ?? "problème Format : " + mapper.RequiredRegex.Pattern;
                        mapper.Required = "#FFE41212";
                        validIteration = false;
                        continue;
                    }

                    if (property != null)
                    {
                        string namespaceStr = property.PropertyType.Namespace ?? "System";
                        tp = property.PropertyType.IsGenericType ? property.PropertyType.GetGenericTypeDefinition() : typeof(string);
                        if (!namespaceStr.StartsWith("System") || (property.PropertyType.IsGenericType && (tp == typeof(ICollection<>))))
                        {
                            if (mapper.VarType?.ToString() == "Selection")
                            {
                                object? obj1 = Activator.CreateInstance(property.PropertyType);
                                bool isAnInt = int.TryParse(mapper.VarValue?.ToString() ?? "", out int resultingInt);
                                bool customText = IsCustomSelectionValue(mapper, isAnInt, resultingInt);
                                if (customText)
                                {
                                    obj1 = mapper.VarValue;
                                }
                                else if (resultingInt >= 0 && resultingInt < mapper.selectionIndexes.Count)
                                {
                                    bool isAnInt2 = int.TryParse(mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0).ToString(), out int resultingInt2);
                                    if ((isAnInt2 && resultingInt2 != -2) || !isAnInt2)
                                    {
                                        obj1 = mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0);
                                    }
                                }
                                else if (resultingInt == -1)
                                {
                                    obj1?.GetType()?.GetProperties().ToList().ForEach(x =>
                                    {
                                        if (x.PropertyType == typeof(string))
                                        {
                                            x.SetValue(obj1, mapper.VarValue?.ToString());
                                        }
                                    });
                                }
                                property.SetValue(ICollectionObjs?[countCopy], Convert.ChangeType(obj1, property.PropertyType, culture));
                            }
                            continue;
                        }
                        else if (mapper.VarType?.ToString() == "Selection")
                        {
                            bool isAnInt = int.TryParse(mapper.VarValue?.ToString() ?? "", out int resultingInt);
                            bool customText = IsCustomSelectionValue(mapper, isAnInt, resultingInt);
                            if (customText)
                            {
                                property.SetValue(ICollectionObjs?[countCopy], mapper.VarValue);
                            }
                            else if (resultingInt >= 0 && resultingInt < mapper.selectionIndexes.Count)
                            {
                                bool isAnInt2 = int.TryParse(mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0).ToString(), out int resultingInt2);
                                if (((isAnInt2 && resultingInt2 != -2) || !isAnInt2) && ICollectionObjs != null)
                                    ICollectionObjs[countCopy] = mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0);
                            }
                            else if (resultingInt == -1)
                            {
                                ICollectionObjs?[countCopy]?.GetType()?.GetProperties().ToList().ForEach(x =>
                                {
                                    if (x.PropertyType == typeof(string))
                                    {
                                        x.SetValue(ICollectionObjs?[countCopy], mapper.VarValue?.ToString());
                                    }
                                });
                            }
                            continue;
                        }

                        if (TypeValidator.ContainsKey(property.PropertyType))
                        {
                            (object, bool) resultingVal = TypeValidator[property.PropertyType](mapper.VarValue ?? "");
                            if (!resultingVal.Item2)
                            {
                                invalidPerIter++;
                                mapper.Required = "#FFE41212";
                                validIteration = false;
                            }
                            else
                            {
                                property.SetValue(ICollectionObjs?[countCopy], Convert.ChangeType(resultingVal.Item1, property.PropertyType, culture));
                            }
                        }
                    }
                }

                Type innerType = firstElm.GetType().GetGenericArguments()[0];
                if (ICollectionObjs?.Count == 1 && (ICollectionObjs[0]?.Equals(Activator.CreateInstance(innerType)) ?? false))
                {
                    ICollectionObjs.Clear();
                }

                for (int k = 0; k < ICollectionObjs?.Count; k++)
                {
                    if (k > count)
                    {
                        ICollectionObjs.RemoveAt(k);
                        k--;
                    }
                    k++;
                }
                firstElm = ICollectionObjs ?? firstElm;
            }
            else
            {
                if (firstElm.GetType().BaseType == typeof(Enum))
                    firstElm = Activator.CreateInstance(firstElm.GetType()) ?? new();
                foreach (VarMapper mapper in firstElmMapper)
                {
                    if (mapper.VarType?.ToString() == "Importer")
                    {
                        continue;
                    }

                    mapper.Required = "#FF000000";
                    PropertyInfo? property = firstElm?.GetType().GetProperty(mapper.VarRealName?.ToString() ?? "");
                    if (mapper.VarValue == null || (mapper.VarValue is string && string.IsNullOrEmpty(mapper.VarValue as string)) || (mapper.VarValue is not string && mapper.VarValue is not int && mapper.VarValue == Activator.CreateInstance(mapper.VarValue?.GetType() ?? typeof(string))))
                    {
                        if ((mapper.RequiredB != null && (string)(mapper.VarType ?? "") != "Button") || (mapper.RequiredB != null && property?.GetValue(firstElm) == null))
                        {
                            mapper.RequiredErrorDescriptor = mapper.RequiredB.ErrorMessage ?? "Obligatoire";
                            mapper.Required = "#FFE41212";
                            validIteration = false;
                            continue;
                        }
                    }

                    if (mapper.RequiredRegex != null && !mapper.RequiredRegex.IsValid(mapper.RegexVarValue))
                    {
                        mapper.RequiredErrorDescriptor = mapper.RequiredRegex.ErrorMessage ?? "problème Format : " + mapper.RequiredRegex.Pattern;
                        mapper.Required = "#FFE41212";
                        validIteration = false;
                        continue;
                    }

                    if (property != null)
                    {
                        string namespaceStr = property.PropertyType.Namespace ?? "System";
                        tp = property.PropertyType.IsGenericType ? property.PropertyType.GetGenericTypeDefinition() : typeof(string);
                        if (!namespaceStr.StartsWith("System"))
                        {
                            if (mapper.VarType?.ToString() == "Selection")
                            {
                                object? obj1 = Activator.CreateInstance(property.PropertyType);
                                bool isAnInt = int.TryParse(mapper.VarValue?.ToString() ?? "", out int resultingInt);

                                if (bindingFunctions.TryGetValue(mapper.VarRealName + "_value_cast", out var func))
                                {
                                    object? res = await AwaitFuncResult(func, mapper.VarValue ?? "");
                                    obj1 = res;
                                }
                                else if (obj1?.GetType() == typeof(string) && IsCustomSelectionValue(mapper, isAnInt, resultingInt))
                                {
                                    obj1 = mapper.VarValue;
                                }
                                else if (resultingInt >= 0 && resultingInt < mapper.selectionIndexes.Count)
                                {
                                    bool isAnInt2 = int.TryParse(mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0).ToString(), out int resultingInt2);
                                    if ((isAnInt2 && resultingInt2 != -2) || !isAnInt2)
                                    {
                                        obj1 = mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0);
                                    }
                                }
                                else if (resultingInt == -1)
                                {
                                    obj1?.GetType()?.GetProperties().ToList().ForEach(x =>
                                    {
                                        if (x.PropertyType == typeof(string))
                                        {
                                            x.SetValue(obj1, mapper.VarValue?.ToString());
                                        }
                                    });
                                }
                                if (property.PropertyType.GetTypeInfo().IsEnum)
                                    property.SetValue(firstElm, Enum.Parse(property.PropertyType, obj1?.ToString()!));
                                else
                                    property.SetValue(firstElm, Convert.ChangeType(obj1, property.PropertyType, culture));
                            }
                            continue;
                        }
                        if (property.PropertyType.IsGenericType && (tp == typeof(ICollection<>) || tp == typeof(ICollection<>)))
                        {
                            bool isAnInt = int.TryParse(mapper.VarValue?.ToString() ?? "", out int resultingInt);
                            bool customText = IsCustomSelectionValue(mapper, isAnInt, resultingInt);
                            if (customText)
                            {
                                property.SetValue(firstElm, mapper.VarValue);
                            }
                            else if (resultingInt >= 0 && resultingInt < mapper.selectionIndexes.Count)
                            {
                                bool isAnInt2 = int.TryParse(mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0).ToString(), out int resultingInt2);
                                if ((isAnInt2 && resultingInt2 != -2) || !isAnInt2)
                                {
                                    property.SetValue(firstElm, mapper.selectionIndexes.ElementAt((Index)resultingInt));
                                }
                            }
                            continue;
                        }
                        if (mapper.VarType?.ToString() == "Selection")
                        {
                            bool isAnInt = int.TryParse(mapper.VarValue?.ToString() ?? "", out int resultingInt);
                            bool customText = IsCustomSelectionValue(mapper, isAnInt, resultingInt);
                            if (bindingFunctions.TryGetValue(mapper.VarRealName + "_value_cast", out var func))
                            {
                                object? res = await AwaitFuncResult(func, mapper.VarValue ?? "");
                                property.SetValue(firstElm, res);
                            }
                            else if (customText)
                            {
                                property.SetValue(firstElm, mapper.VarValue);
                            }
                            else if (resultingInt >= 0 && resultingInt < mapper.selectionIndexes.Count)
                            {
                                bool isAnInt2 = int.TryParse(mapper.selectionIndexes.ElementAt((Index?)resultingInt ?? 0).ToString(), out int resultingInt2);
                                if ((isAnInt2 && resultingInt2 != -2) || !isAnInt2)
                                {
                                    property.SetValue(firstElm, mapper.selectionIndexes.ElementAt((Index)resultingInt));
                                }
                            }
                            else if (resultingInt == -1)
                            {
                                firstElm?.GetType()?.GetProperties().ToList().ForEach(x =>
                                {
                                    if (x.PropertyType == typeof(string))
                                    {
                                        x.SetValue(firstElm, mapper.VarValue?.ToString());
                                    }
                                });
                            }
                            continue;
                        }

                        if (TypeValidator.ContainsKey(property.PropertyType))
                        {
                            (object, bool) resultingVal = TypeValidator[property.PropertyType](mapper.VarValue ?? "");
                            if (!resultingVal.Item2)
                            {
                                mapper.Required = "#FFE41212";
                                validIteration = false;
                            }
                            else
                            {
                                property.SetValue(firstElm, Convert.ChangeType(resultingVal.Item1, property.PropertyType, culture));
                            }
                        }
                    }
                    else if (mapper.VarRealValue != null && ((bool?)mapper.VarValue ?? false))
                    {
                        firstElm = (int)firstElm! | (int?)mapper.VarRealValue ?? 0;
                    }
                }
            }

            if (!validIteration)
            {
                ClientControl.ItemsSource = new List<string>();
                ClientControl.ItemsSource = firstElmMapper;
                return;
            }

            if (bindingFunctions.TryGetValue("postProcessingFunction", out var postProcessingFunction))
            {
                object? res = await AwaitFuncResult(postProcessingFunction, firstElm ?? "");
                if (res != null)
                    firstElm = res;
            }

            if (bindingFunctions.TryGetValue("saveFunction", out var saveFunc))
            {
                object? res = await AwaitFuncResult(saveFunc, firstElm ?? "");
            }

            end?.Invoke();
            NavigationService.GoBack();
        }

        private async void AddICollectionButton_Click(object sender, RoutedEventArgs e)
        {
            Button btn = (Button)sender;
            string? tag = btn.CommandParameter?.ToString();
            if (tag != null)
            {
                Type type = firstElm.GetType();
                PropertyInfo? prop = type.GetProperty(tag);
                if (prop != null)
                {
                    Type propType = prop.PropertyType;
                    tempPropertyName = prop.Name;
                    Dictionary<string, Func<object, object?>> instanceDic = bindingFunctions.ToDictionary(entry => entry.Key,
                                                                                                         entry => entry.Value);
                    instanceDic["saveFunction"] = MergeICollectionEntry;
                    object obj = prop.GetValue(firstElm) ?? Activator.CreateInstance(propType) ?? "";

                    bindingFunctions.TryGetValue(prop.Name + "_interceptor", out var func);
                    if (func == null)
                    {
                        NavigationService.Content = (object)new ItemEditorPage(obj, instanceDic, prop.Name, null);
                        return;
                    }
                    object? res = await AwaitFuncResult(func, obj);
                    NavigationService.Content = new ItemEditorPage(res ?? obj, instanceDic, prop.Name, null);
                }
            }
        }

        private void RemoveICollectionEntryButton_Click(object sender, RoutedEventArgs e)
        {
            Button btn = (Button)sender;
            IList ICollectionObjs = (IList)firstElm;
            int tag = int.Parse(btn.CommandParameter.ToString() ?? "-99999999999");

            while (firstElmMapper.FirstOrDefault(x => x.Reference == tag) != null)
            {
                VarMapper varMapper = firstElmMapper.First(x => x.Reference == tag);
                _ = firstElmMapper.Remove(varMapper);
            }

            _ = firstElmMapper.Select(x =>
            {
                if (x.Reference > tag)
                {
                    x.Reference--;
                }
                return x;
            });
            if (tag < ICollectionObjs.Count)
            {
                ICollectionObjs.RemoveAt(tag);
                Type innerType = firstElm.GetType().GetGenericArguments()[0];
                if (ICollectionObjs?.Count == 1 && (ICollectionObjs[0]?.Equals(Activator.CreateInstance(innerType)) ?? false))
                {
                    ICollectionObjs.Clear();
                }
                firstElm = ICollectionObjs ?? firstElm;
            }
        }

        private void FolderSelectButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: VarMapper mapper })
            {
                Microsoft.Win32.OpenFolderDialog dlg = new();
                if (dlg.ShowDialog() == true)
                {
                    mapper.VarValue = dlg.FolderName;
                }
            }
        }

        private void FileSelectButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: VarMapper mapper })
            {
                Microsoft.Win32.OpenFileDialog dlg = new()
                {
                    Filter = "All (*.*)|*.*"
                };
                if (dlg.ShowDialog() == true)
                {
                    mapper.VarValue = dlg.FileName;
                }
            }
        }

        private void CallFuncButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: VarMapper mapper })
            {
                mapper.EditFunc?.Invoke(sender, e);
            }
        }

        private void AddICollectionEntryButton_Click(object sender, RoutedEventArgs e)
        {
            Type innerType = firstElm.GetType().GetGenericArguments()[0];
            try
            {
                object? instance = Activator.CreateInstance(innerType);
                IList ICollectionObjs = (IList)firstElm;
                _ = ICollectionObjs.Add(instance ?? throw new Exception());
                firstElm = ICollectionObjs;
                countVarMappersPerInstance = 0;
                _ = AddToMapperAsync(instance, firstElmMapper.Last().Reference + 1);
                firstElmMapper[^1].RemoveButton = "Button";
            }
            catch { }
        }

        private object? MergeICollectionEntry(object obj)
        {
            if (bindingFunctions.TryGetValue(tempPropertyName + "_interceptor_end", out var func))
            {
                object? res = func.Invoke(obj);
                if (res is Task task)
                {
                    return task;
                }
                if (res != null)
                {
                    _ = res.GetType();
                    PropertyInfo? propI = firstElm.GetType().GetProperty(tempPropertyName);
                    propI?.SetValue(firstElm, res);
                    foreach (VarMapper item in firstElmMapper)
                    {
                        if (item?.VarRealName?.ToString() == tempPropertyName)
                        {
                            item.VarValue = res;
                        }
                    }
                }
                return obj;
            }

            Type type = firstElm.GetType();
            PropertyInfo? prop = type.GetProperty(tempPropertyName);
            Type propType = obj.GetType().IsGenericType ? obj.GetType().GetGenericTypeDefinition() : obj.GetType();
            if (propType.IsGenericType && (propType == typeof(ICollection) || propType == typeof(IList) || propType == typeof(List<>)))
            {
                prop?.SetValue(firstElm, obj);
                foreach (VarMapper item in firstElmMapper)
                {
                    if (item?.VarRealName?.ToString() == tempPropertyName)
                    {
                        item.VarValue = obj;
                    }
                }
            }
            else
            {
                if (prop?.PropertyType.BaseType == typeof(Enum))
                    prop?.SetValue(firstElm, Enum.ToObject(prop.PropertyType, obj));
                else
                    prop?.SetValue(firstElm, Convert.ChangeType(obj, prop.PropertyType, culture));
                foreach (VarMapper item in firstElmMapper)
                {
                    if (item?.VarRealName?.ToString() == tempPropertyName)
                    {
                        item.VarValue = obj;
                    }
                }
            }
            return obj;
        }

        private async void ImporterButton_Click(object sender, RoutedEventArgs e)
        {
            Button btn = (Button)sender;
            int tag = int.Parse(btn.Tag?.ToString() ?? "0");
            VarMapper? importer = firstElmMapper.FirstOrDefault(x => x.ID == tag);
            if (importer == null) return;

            VarMapper? reference = firstElmMapper.FirstOrDefault(y => y.ID == int.Parse(importer.VarValue?.ToString() ?? "0"));
            if (reference == null || !bindingFunctions.TryGetValue(reference.VarRealName + "_Importer", out var importerFunc)) return;

            object? res = await AwaitFuncResult(importerFunc, reference?.VarValue ?? "");
            if (res == null)
            {
                foreach (VarMapper x in firstElmMapper)
                {
                    if (x.ID == reference?.ID)
                    {
                        x.VarValue = "Erreur, veuillez réessayer";
                    }
                }
                ClientControl.ItemsSource = new List<string>();
                ClientControl.ItemsSource = firstElmMapper;
                return;
            }

            Type type = res.GetType();
            foreach (string importerVal in importer.SelectionOptions)
            {
                PropertyInfo? prop = type.GetProperty(importerVal);
                if (prop?.GetValue(res) != null)
                {
                    foreach (VarMapper x in firstElmMapper)
                    {
                        if (x.Reference == importer.Reference && x.VarRealName?.ToString() == importerVal)
                        {
                            Type tp = firstElm.GetType().IsGenericType ? firstElm.GetType().GetGenericTypeDefinition() : typeof(string);
                            if (firstElm.GetType().IsGenericType && (tp == typeof(ICollection) || tp == typeof(IList) || tp == typeof(List<>)))
                            {
                                IList? ICollectionObjs = prop.GetValue(firstElm) == null ? (IList?)Activator.CreateInstance(prop.PropertyType) : (IList?)prop.GetValue(firstElm);
                                IList? collection1 = (IList?)prop.GetValue(res);
                                foreach (object? y in collection1 ?? ((IList)new List<object>()))
                                {
                                    _ = (ICollectionObjs?.Add(y));
                                }
                                prop.SetValue(firstElm, ICollectionObjs);
                            }
                            else
                            {
                                x.SecretVal = prop.GetValue(res);
                            }
                        }
                    }
                }
            }
            ClientControl.ItemsSource = new List<string>();
            ClientControl.ItemsSource = firstElmMapper;
        }

        private bool _updatingComboBox = false;
        private bool _dropDownOpenedFromTyping = false;

        private void ComboBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is not ComboBox cb || cb.ItemsSource == null) return;

            _updatingComboBox = true;
            try
            {
                if (cb.DataContext is VarMapper vm)
                {
                    string? current = vm.VarValue?.ToString();
                    bool isIndex = int.TryParse(current, out int idx);
                    bool isCustomEntry = vm.Editable && !string.IsNullOrEmpty(current) && !isIndex;
                    cb.SelectedIndex = isCustomEntry ? 1 : isIndex ? idx : -1;
                    if (cb.SelectedItem != null)
                        cb.Text = cb.SelectedItem.ToString();
                }
            }
            finally
            {
                _updatingComboBox = false;
            }

            if (CollectionViewSource.GetDefaultView(cb.ItemsSource) is not CollectionView view) return;
            view.Filter = o =>
            {
                if (ReferenceEquals(o, cb.SelectedItem)) return true;
                string filterText = cb.DataContext is VarMapper mapper ? mapper.SelectionFilter : "";
                if (string.IsNullOrEmpty(filterText)) return true;
                return (o?.ToString() ?? "").IndexOf(filterText, StringComparison.OrdinalIgnoreCase) >= 0;
            };

            if (cb.Template.FindName("PART_EditableTextBox", cb) is TextBox editBox)
                editBox.GotKeyboardFocus += EditBox_GotKeyboardFocus;
        }

        private void EditBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_updatingComboBox) return;
            if (sender is not TextBox editBox || editBox.TemplatedParent is not ComboBox cb) return;
            if (cb.DataContext is not VarMapper vm || cb.ItemsSource == null) return;
            if (!string.IsNullOrEmpty(editBox.Text)) return;

            ApplySelectionFilter(cb, vm, "");
            if (!cb.IsDropDownOpen)
            {
                _dropDownOpenedFromTyping = true;
                cb.IsDropDownOpen = true;
            }
        }

        private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingComboBox) return;
            if (sender is not ComboBox cb || cb.DataContext is not VarMapper vm) return;

            _updatingComboBox = true;
            try
            {
                if (cb.ItemsSource is ICollection<string> options)
                {
                    int fullIndex = cb.SelectedItem != null
                        ? IndexOfOption(options, cb.SelectedItem.ToString())
                        : -1;
                    if (fullIndex < 0)
                    {
                        fullIndex = cb.Items.Count == options.Count && cb.SelectedIndex >= 0
                            ? cb.SelectedIndex
                            : IndexOfOption(options, cb.Text);
                    }
                    if (fullIndex >= 0)
                    {
                        if (vm.Editable && fullIndex == 1)
                        {
                            vm.VarValue = "";
                            vm.SecretVal = "";
                            FocusCustomSelectionTextBox(cb);
                        }
                        else
                        {
                            vm.VarValue = fullIndex.ToString();
                            vm.SecretVal = fullIndex.ToString();
                        }
                    }
                }
            }
            finally
            {
                _updatingComboBox = false;
            }
        }

        private void ComboBoxFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_updatingComboBox) return;
            if (sender is not ComboBox cb || cb.DataContext is not VarMapper vm || cb.ItemsSource == null) return;

            string searchText = cb.Text ?? "";

            bool isSelectionEcho = cb.SelectedItem != null
                && string.Equals(searchText, cb.SelectedItem.ToString(), StringComparison.Ordinal);

            if (cb.SelectedItem != null && !isSelectionEcho)
            {
                _updatingComboBox = true;
                try
                {
                    cb.SelectedIndex = -1;
                    cb.Text = searchText;
                    if (cb.Template.FindName("PART_EditableTextBox", cb) is TextBox editBox)
                        editBox.CaretIndex = editBox.Text.Length;
                }
                finally
                {
                    _updatingComboBox = false;
                }
            }

            ApplySelectionFilter(cb, vm, searchText);

            if (!cb.IsDropDownOpen)
            {
                bool editBoxFocused = cb.Template.FindName("PART_EditableTextBox", cb) is TextBox focusedBox
                    && Keyboard.FocusedElement == focusedBox;
                bool shouldOpen = !string.IsNullOrEmpty(vm.SelectionFilter)
                    || (string.IsNullOrEmpty(cb.Text) && editBoxFocused);
                if (shouldOpen)
                {
                    _dropDownOpenedFromTyping = true;
                    cb.IsDropDownOpen = true;
                }
            }
        }

        private static void ApplySelectionFilter(ComboBox cb, VarMapper vm, string newFilter)
        {
            if (string.Equals(vm.SelectionFilter, newFilter, StringComparison.Ordinal)) return;

            vm.SelectionFilter = newFilter;
            if (CollectionViewSource.GetDefaultView(cb.ItemsSource) is CollectionView view)
                view.Refresh();
        }

        private void ComboBox_DropDownClosed(object sender, object e)
        {
            if (sender is not ComboBox cb || cb.DataContext is not VarMapper vm || cb.ItemsSource == null) return;

            _dropDownOpenedFromTyping = false;
            ApplySelectionFilter(cb, vm, "");

            _updatingComboBox = true;
            try
            {
                cb.Text = ResolveDisplayedText(cb, vm);
            }
            finally
            {
                _updatingComboBox = false;
            }
        }

        private void ComboBox_DropDownOpened(object sender, object e)
        {
            if (sender is not ComboBox cb || !cb.IsEditable) return;
            if (cb.Template.FindName("PART_EditableTextBox", cb) is not TextBox editBox) return;

            bool openedFromTyping = _dropDownOpenedFromTyping;
            _dropDownOpenedFromTyping = false;

            cb.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                editBox.Focus();
                if (openedFromTyping)
                    editBox.Select(editBox.Text.Length, 0);
                else
                    editBox.SelectAll();
            }));
        }

        private static string ResolveDisplayedText(ComboBox cb, VarMapper vm)
        {
            if (cb.SelectedItem != null)
                return cb.SelectedItem.ToString() ?? "";

            if (int.TryParse(vm.VarValue?.ToString(), out int idx)
                && idx >= 0 && idx < vm.SelectionOptions.Count)
                return vm.SelectionOptions.ElementAt(idx);

            return "";
        }

        private static int IndexOfOption(ICollection<string> options, string? text)
        {
            if (string.IsNullOrEmpty(text)) return -1;
            int i = 0;
            foreach (string option in options)
            {
                if (string.Equals(option, text, StringComparison.OrdinalIgnoreCase)) return i;
                i++;
            }
            return -1;
        }

        private static void FocusCustomSelectionTextBox(ComboBox cb)
        {
            if (cb.Parent is not Panel panel) return;
            if (panel.Children.OfType<TextBox>().FirstOrDefault(t => t.Tag is true) is not TextBox customBox) return;
            customBox.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => customBox.Focus()));
        }

        private static bool IsCustomSelectionValue(VarMapper mapper, bool isAnInt, int resultingInt)
        {
            return mapper.VarValue is string
                && (!isAnInt || resultingInt < 0 || resultingInt >= mapper.selectionIndexes.Count);
        }

        public class SelectedItemsConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                return value is not IEnumerable<object> selectedItems || !selectedItems.Any() ? "Select options" : (object)string.Join(", ", selectedItems.Select(i => i.ToString()));
            }

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            {
                throw new NotImplementedException();
            }
        }

        private (bool, int) ValidationUIUpdate = (false, 0);
        private void TextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            TextBox textBox = (TextBox)sender;
            string secretVal = textBox.Text;
            VarMapper vmp = (VarMapper)textBox.DataContext;
            if (vmp.VarValue is null)
                vmp.VarValue = "";
            if (vmp.Secret)
            {
                string realValue = vmp.VarValue.ToString() ?? "";
                int oldLength = realValue.Length;
                int newLength = secretVal.Length;

                textBox.TextChanged -= TextBox_TextChanged;
                int caretIndex = textBox.CaretIndex;
                bool hasAdditions = false;
                bool hasRemovals = false;
                int changeStart = -1;
                int addedCount = 0;
                int removedCount = 0;
                foreach (TextChange change in e.Changes)
                {
                    if (change.AddedLength > 0)
                    {
                        hasAdditions = true;
                        addedCount += change.AddedLength;
                        if (changeStart == -1) changeStart = change.Offset;
                    }
                    if (change.RemovedLength > 0)
                    {
                        hasRemovals = true;
                        removedCount += change.RemovedLength;
                        if (changeStart == -1) changeStart = change.Offset;
                    }
                }

                if (hasRemovals && hasAdditions)
                {
                    string addedText = secretVal.Substring(changeStart, addedCount);
                    realValue = realValue.Remove(changeStart, removedCount);
                    realValue = realValue.Insert(changeStart, addedText);
                }
                else if (hasAdditions)
                {
                    string addedText = secretVal.Substring(changeStart, addedCount);
                    realValue = realValue.Insert(changeStart, addedText);
                }
                else if (hasRemovals)
                {
                    realValue = realValue.Remove(changeStart, removedCount);
                }

                vmp.VarValue = realValue;
                textBox.Text = new string('*', realValue.Length);
                textBox.CaretIndex = Math.Min(caretIndex, textBox.Text.Length);
                textBox.TextChanged += TextBox_TextChanged;
            }
            else
                vmp.VarValue = secretVal;

            if (vmp.RequiredRegex != null)
            {
                if (!vmp.RequiredRegex.IsValid(vmp.RegexVarValue))
                {
                    vmp.RequiredErrorDescriptor = vmp.RequiredRegex.ErrorMessage ?? "";
                    vmp.Required = "#FFE41212";
                }
                else
                {
                    vmp.RequiredErrorDescriptor = "";
                    vmp.Required = Colors.Green.ToString();
                }
                firstElmMapper.Remove(vmp);
                vmp.SecretVal = secretVal;
                ValidationUIUpdate = (true, textBox.CaretIndex);
                firstElmMapper.Insert(vmp.ID, vmp);
            }
        }

        private void TextBox_Loaded(object sender, RoutedEventArgs e)
        {
            if (!ValidationUIUpdate.Item1)
                return;
            TextBox uiElement = (TextBox)sender;
            uiElement.CaretIndex = ValidationUIUpdate.Item2;
            uiElement.Focus();
            ValidationUIUpdate = (false, 0);
        }

        private void Page_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (IsKeyboardFocusInComboBox())
                    return;
                SaveButton_Click(sender, new());
            }

            if (e.Key == Key.Tab)
            {
                if (Keyboard.FocusedElement is ScrollViewer)
                {
                    e.Handled = true;
                    MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                }
            }
        }

        private static bool IsKeyboardFocusInComboBox()
        {
            DependencyObject? current = Keyboard.FocusedElement as DependencyObject;
            while (current != null)
            {
                if (current is ComboBox or ComboBoxItem)
                    return true;
                DependencyObject? parent = current is Visual || current is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : null;
                current = parent ?? LogicalTreeHelper.GetParent(current);
            }
            return false;
        }
    }
}