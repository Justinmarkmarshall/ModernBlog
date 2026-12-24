{{- define "api.env" -}}
- name: ASPNETCORE_ENVIRONMENT
  value: {{ .Values.environment | quote }}
- name: Bearer__Mode
  value: {{ .Values.bearer.mode | quote }}
- name: Bearer__ProfileTtlSeconds
  value: {{ .Values.bearer.profileTtlSeconds | quote }}
- name: Bearer__UserInfoTimeoutSeconds
  value: {{ .Values.bearer.userInfoTimeoutSeconds | quote }}
{{- range $name, $provider := .Values.bearer.providers }}
- name: Bearer__Providers__{{ $name }}__Enabled
  value: {{ $provider.enabled | quote }}
{{- if $provider.enabled }}
- name: Bearer__Providers__{{ $name }}__Issuer
  value: {{ $provider.issuer | quote }}
- name: Bearer__Providers__{{ $name }}__Audience
  value: {{ $provider.audience | quote }}
- name: Bearer__Providers__{{ $name }}__Scope
  value: {{ $provider.scope | quote }}
{{- end }}
{{- end }}
- name: ConnectionStrings__DefaultConnection
  value: {{ printf "Data Source=/app/Data/%s" .Values.database.file | quote }}
- name: Database__MigrateOnStartup
  value: {{ .Values.database.migrateOnStartup | quote }}
- name: Logging__LogLevel__Default
  value: {{ .Values.logging.default | quote }}
- name: Logging__LogLevel__ModernBlog.Api.Infrastructure
  value: {{ .Values.logging.identity | quote }}
{{- with .Values.valkey.secretName }}
- name: ConnectionStrings__Valkey
  valueFrom:
    secretKeyRef:
      name: {{ . | quote }}
      key: {{ $.Values.valkey.secretKey | quote }}
{{- end }}
{{- if .Values.trustedCAConfigMap }}
- name: SSL_CERT_FILE
  value: /etc/modernblog/ca.crt
{{- end }}
{{- end }}
