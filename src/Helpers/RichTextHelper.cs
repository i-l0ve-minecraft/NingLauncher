using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using HtmlAgilityPack;

namespace NingLauncher.Helpers
{
    public static class RichTextHelper
    {
        public static FlowDocument Parse(string text)
        {
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14,
                Foreground = (Brush)Application.Current.FindResource("Text")
            };

            if (string.IsNullOrWhiteSpace(text)) return doc;

            // Конвертируем базовый Markdown в HTML, если нет HTML тегов
            if (!Regex.IsMatch(text, "<[a-z][\\s\\S]*>"))
            {
                text = Regex.Replace(text, @"\*\*(.*?)\*\*", "<b>$1</b>");
                text = Regex.Replace(text, @"\*(.*?)\*", "<i>$1</i>");
                text = Regex.Replace(text, @"`(.*?)`", "<code style='background-color:#2A3040; padding:2px 4px;'>$1</code>");
                text = Regex.Replace(text, @"\[(.*?)\]\((.*?)\)", "<a href='$2'>$1</a>");
                text = Regex.Replace(text, @"\n", "<br/>");
            }

            var htmlDoc = new HtmlDocument();
            htmlDoc.LoadHtml(text);

            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };

            // ИСПРАВЛЕНО: передаем paragraph.Inlines вместо paragraph
            ParseNode(htmlDoc.DocumentNode, paragraph.Inlines);

            doc.Blocks.Add(paragraph);

            return doc;
        }

        private static void ParseNode(HtmlNode node, InlineCollection inlines)
        {
            foreach (var child in node.ChildNodes)
            {
                if (child.NodeType == HtmlNodeType.Text)
                {
                    var text = HtmlEntity.DeEntitize(child.InnerText);
                    if (!string.IsNullOrWhiteSpace(text))
                        inlines.Add(new Run(text));
                }
                else if (child.NodeType == HtmlNodeType.Element)
                {
                    switch (child.Name.ToLower())
                    {
                        case "br":
                            inlines.Add(new LineBreak());
                            break;
                        case "b":
                        case "strong":
                            inlines.Add(new Bold(new Run(HtmlEntity.DeEntitize(child.InnerText))));
                            break;
                        case "i":
                        case "em":
                            inlines.Add(new Italic(new Run(HtmlEntity.DeEntitize(child.InnerText))));
                            break;
                        case "a":
                            var link = new Hyperlink(new Run(HtmlEntity.DeEntitize(child.InnerText)))
                            {
                                NavigateUri = new Uri(child.GetAttributeValue("href", "#"), UriKind.RelativeOrAbsolute)
                            };
                            inlines.Add(link);
                            break;
                        default:
                            // Для span, div и p просто рекурсивно идем глубже
                            ParseNode(child, inlines);
                            break;
                    }
                }
            }
        }
    }
}