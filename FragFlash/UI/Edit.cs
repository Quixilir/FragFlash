using System;
using System.Globalization;
using System.Windows.Data;

namespace FragFlash
{
    /// <summary>A two-way binding that also reports when the user changed something.</summary>
    public sealed class Edit : Binding
    {
        public Edit(string path) : base(path)
        {
            Mode = BindingMode.TwoWay;
            NotifyOnSourceUpdated = true;
        }
    }

    /// <summary>Connects an enum to the position of a list item.</summary>
    public sealed class EnumIndex : IValueConverter
    {
        public object Convert(object value, Type type, object parameter, CultureInfo culture) => System.Convert.ToInt32(value);
        public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => Enum.ToObject(type, value);
    }
}
