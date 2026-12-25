# {{ .Title }}
{{ with .Params.mainTopic }}
**Основная тема:** {{ . }}
{{ end }}

Подробности встречи – темы, мнения, выводы и запись – доступны участникам сообщества: {{ .Permalink }}
{{- with .Params.nextQuestions }}
## Что обсудим дальше
{{ range . }}- {{ .question }}{{ with .answeredIn }} – обсудили в {{ . }}{{ end }}
{{ end }}{{ end }}
