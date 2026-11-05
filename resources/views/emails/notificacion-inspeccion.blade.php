<!DOCTYPE html>
<html lang="es">

<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <meta name="color-scheme" content="light">
    <title>Notificación de Inspección</title>
    <style>
        body {
            font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif;
            line-height: 1.6;
            color: #11182A;
            background-color: #F5F6F9;
            margin: 0;
            padding: 0;
        }

        .container {
            max-width: 600px;
            margin: 20px auto;
            background: #ffffff;
            border-radius: 8px;
            overflow: hidden;
            box-shadow: 0 2px 10px rgba(0, 0, 0, 0.1);
        }

        .brand {
            background-color: #11182A;
            padding: 20px;
            text-align: center;
        }

        .brand img {
            display: inline-block;
            width: 220px;
            max-width: 80%;
            height: auto;
            border: 0;
        }

        .header {
            padding: 24px 20px;
            text-align: center;
        }

        .header-felicitaciones {
            background-color: #137539;
            color: #ffffff;
        }

        .header-pendientes {
            background-color: #FB7214;
            color: #11182A;
        }

        .header h1 {
            margin: 0;
            font-size: 28px;
            font-weight: 600;
        }

        .header-icon {
            font-size: 48px;
            margin-bottom: 10px;
        }

        .content {
            padding: 30px 20px;
        }

        .greeting {
            font-size: 18px;
            margin-bottom: 20px;
            color: #5A6172;
        }

        .info-box {
            background-color: #F5F6F9;
            border-left: 4px solid #FB7214;
            padding: 15px;
            margin: 20px 0;
            border-radius: 4px;
        }

        .info-box h3 {
            margin: 0 0 10px 0;
            color: #11182A;
            font-size: 16px;
        }

        .info-box p {
            margin: 5px 0;
            font-size: 14px;
        }

        .resultados {
            margin: 20px 0;
        }

        .resultado-item {
            background-color: #fff;
            border: 1px solid #D7D8DA;
            border-radius: 6px;
            padding: 15px;
            margin-bottom: 15px;
        }

        .resultado-header {
            display: flex;
            justify-content: space-between;
            align-items: center;
            margin-bottom: 10px;
        }

        .resultado-titulo {
            font-weight: 600;
            color: #11182A;
            font-size: 16px;
        }

        .badge {
            padding: 4px 12px;
            border-radius: 12px;
            font-size: 12px;
            font-weight: 600;
            text-transform: uppercase;
        }

        .badge-pendiente {
            background-color: #FDECEC;
            color: #C9262F;
        }

        .badge-proceso {
            background-color: #FFF4D6;
            color: #8F5A00;
        }

        .badge-ejecutado {
            background-color: #E7EAF1;
            color: #11182A;
        }

        .badge-cerrado {
            background-color: #E3F4E8;
            color: #137539;
        }

        .resultado-descripcion {
            color: #5A6172;
            font-size: 14px;
            margin-top: 8px;
        }

        .riesgo {
            display: inline-block;
            padding: 3px 10px;
            border-radius: 8px;
            font-size: 12px;
            font-weight: 600;
            margin-top: 8px;
        }

        .riesgo-alto {
            background-color: #FDECEC;
            color: #C9262F;
        }

        .riesgo-medio {
            background-color: #FFF4D6;
            color: #8F5A00;
        }

        .riesgo-bajo {
            background-color: #E3F4E8;
            color: #137539;
        }

        .roles-info {
            margin-top: 20px;
            padding: 15px;
            background-color: #F5F6F9;
            border-radius: 6px;
        }

        .roles-info h4 {
            margin: 0 0 10px 0;
            color: #11182A;
            font-size: 14px;
        }

        .role-badge {
            display: inline-block;
            background-color: #11182A;
            color: white;
            padding: 4px 10px;
            border-radius: 12px;
            font-size: 12px;
            margin-right: 6px;
            margin-bottom: 6px;
        }

        .footer {
            background-color: #F5F6F9;
            padding: 20px;
            text-align: center;
            font-size: 12px;
            color: #5A6172;
        }

        .footer a {
            color: #B34700;
            text-decoration: none;
        }

        .btn-ver-inspeccion {
            display: inline-block;
            background-color: #82C633;
            color: #11182A !important;
            padding: 14px 32px;
            border-radius: 25px;
            text-decoration: none;
            font-weight: 600;
            font-size: 16px;
            margin: 20px 0;
        }

        .cta-section {
            text-align: center;
            margin: 30px 0;
            padding: 20px;
            background-color: #F5F6F9;
            border-radius: 8px;
        }

        .cta-section p {
            margin-bottom: 15px;
            color: #5A6172;
        }
    </style>
    <!--[if mso]>
    <style type="text/css">
        .btn-ver-inspeccion {
            background-color: #82C633 !important;
        }
    </style>
    <![endif]-->
</head>

<body>
    <div class="container">
        <!-- Marca -->
        <div class="brand">
            <img src="{{ $message->embed(public_path('images/email/logo-movitecnica.png')) }}" alt="Movitécnica" width="220">
        </div>

        <!-- Header -->
        <div class="header {{ $tipo === 'felicitaciones' ? 'header-felicitaciones' : 'header-pendientes' }}">
            <div class="header-icon">
                {{ $tipo === 'felicitaciones' ? '✓' : '⚠' }}
            </div>
            <h1>
                {{ $tipo === 'felicitaciones' ? 'Inspección Completada' : 'Resultados Pendientes' }}
            </h1>
        </div>

        <!-- Content -->
        <div class="content">
            <p class="greeting">
                Hola <strong>{{ $personal->nombres }} {{ $personal->apellido_paterno }}</strong>,
            </p>

            @if ($tipo === 'felicitaciones')
                <p>¡Felicitaciones! Se han completado todos los resultados de la inspección.</p>
            @else
                <p>Tienes resultados pendientes que requieren tu atención en la siguiente inspección:</p>
            @endif

            <!-- Información de la Inspección -->
            <div class="info-box">
                <h3>📋 Detalles de la Inspección</h3>
                <h4><strong>Número de Registro:</strong> {{ $inspeccion->numero_registro ?? 'N/A' }}</h4>
                <p><strong>Empresa:</strong> {{ $inspeccion->empresa->name ?? 'N/A' }}</p>
                <p><strong>Sede:</strong> {{ $inspeccion->fundo->nombre ?? ($inspeccion->fundo_nombre ?? 'N/A') }}</p>
                <p><strong>Área:</strong> {{ $inspeccion->area->name ?? 'N/A' }}</p>
                {{-- 03:52 p.m. --}}
                <p><strong>Fecha:</strong> {{ \Carbon\Carbon::parse($inspeccion->fecha_hora_inspeccion)->format('d/m/Y h:i A') }}
                </p>
                <p><strong>Tipo:</strong> {{ $inspeccion->tipo_inspeccion }}</p>
            </div>

            <!-- Roles asignados -->
            @if (count($roles) > 0)
                <div class="roles-info">
                    <h4>Tus roles en esta inspección:</h4>
                    @foreach ($roles as $rol)
                        <span class="role-badge">
                            @if ($rol === 'responsable')
                                Responsable del Resultado
                            @elseif($rol === 'visor')
                                Visor (Solo Lectura)
                            @elseif($rol === 'responsable_levantamiento')
                                Responsable de Levantamiento
                            @endif
                        </span>
                    @endforeach
                </div>
            @endif

            <!-- Resultados/Hallazgos -->
            <div class="resultados">
                <h3>Resultados Asignados ({{ count($resultados) }})</h3>

                @foreach ($resultados as $index => $resultado)
                    <div class="resultado-item">
                        <div class="resultado-header">
                            <span class="resultado-titulo">Resultado #{{ $index + 1 }}</span>
                            <span class="badge badge-{{ strtolower($resultado->estado) }}">
                                {{ $resultado->estado }}
                            </span>
                        </div>

                        <p class="resultado-descripcion">
                            {{ $resultado->descripcion }}
                        </p>

                        <div>
                            <span class="riesgo riesgo-{{ strtolower($resultado->nivel_riesgo) }}">
                                Riesgo {{ $resultado->nivel_riesgo }}
                            </span>
                        </div>

                        @if ($resultado->accion_tomar)
                            <p style="margin-top: 10px; font-size: 13px; color: #5A6172;">
                                <strong>Acción:</strong> {{ $resultado->accion_tomar }}
                            </p>
                        @endif

                        {{-- agregar responsable de resultado --}}

                        @if (isset($resultado->responsable))
                            <p style="margin-top: 8px; font-size:13px; color:#5A6172;">
                                <strong>Responsable del Resultado:</strong>
                                {{ $resultado->responsable->nombres ?? '' }}
                                {{ $resultado->responsable->apellido_paterno ?? '' }}
                            </p>
                        @endif


                        @if (isset($resultado->responsablesLevantamiento) && count($resultado->responsablesLevantamiento) > 0)
                            <p style="margin-top: 8px; font-size:13px; color:#5A6172;">
                                <strong>Responsable(s) de Levantamiento:</strong>
                                @foreach ($resultado->responsablesLevantamiento as $r)
                                    {{ ($r->nombres ?? ($r->personal->nombres ?? '')) . ' ' . ($r->apellido_paterno ?? ($r->personal->apellido_paterno ?? '')) }}
                                    @if (!$loop->last)
                                        ,
                                    @endif
                                @endforeach
                            </p>
                        @endif

                        @if (isset($resultado->foto_final_estado) && $resultado->foto_final_estado === 'rechazada')
                            <p style="margin-top:8px; font-size:13px; color:#C9262F;">
                                <strong>Registro fotográfico por corregir:</strong>
                                <br>
                                @if (!empty($resultado->foto_final_comentario))
                                    <em>{{ $resultado->foto_final_comentario }}</em>
                                @else
                                    <em>Sin comentarios.</em>
                                @endif
                            </p>
                        @endif
                    </div>
                @endforeach
            </div>

            <!-- Botón para ver inspección -->
            <div class="cta-section">
                @if ($tipo === 'pendientes')
                    <p>Ingresa al sistema para revisar y trabajar en estos resultados:</p>
                @else
                    <p>Puedes ver los detalles de la inspección aquí:</p>
                @endif

                <!-- Botón bulletproof compatible con Outlook -->
                <table role="presentation" cellspacing="0" cellpadding="0" border="0" align="center"
                    style="margin: auto;">
                    <tr>
                        <td style="border-radius: 25px; background-color: #82C633;">
                            <!--[if mso]>
                            <v:roundrect xmlns:v="urn:schemas-microsoft-com:vml" xmlns:w="urn:schemas-microsoft-com:office:word" href="{{ config('app.frontend_url') }}/mis-inspecciones" style="height:48px;v-text-anchor:middle;width:200px;" arcsize="50%" strokecolor="#82C633" fillcolor="#82C633">
                            <w:anchorlock/>
                            <center style="color:#11182A;font-family:sans-serif;font-size:16px;font-weight:bold;">📋 Ver Inspección</center>
                            </v:roundrect>
                            <![endif]-->
                            <!--[if !mso]><!-->
                            <a href="{{ config('app.frontend_url') }}/mis-inspecciones/{{ $inspeccion->id }}"
                                style="background-color: #82C633; border-radius: 25px; color: #11182A; display: inline-block; font-family: sans-serif; font-size: 16px; font-weight: bold; line-height: 48px; text-align: center; text-decoration: none; width: 200px; -webkit-text-size-adjust: none;">
                                📋 Ver Inspección
                            </a>
                            <!--<![endif]-->
                        </td>
                    </tr>
                </table>
            </div>

            @if ($tipo === 'felicitaciones')
                <p style="margin-top: 20px; font-size: 14px; color: #5A6172; text-align: center;">
                    Gracias por tu compromiso con la seguridad y calidad en el trabajo.
                </p>
            @endif
        </div>

        <!-- Footer -->
        <div class="footer">
            <p><strong>Movitécnica</strong> · Movemos la industria</p>
            <p>Este es un correo automático del Sistema de Inspecciones SST.</p>
            <p>Si tienes alguna duda, contacta al administrador del sistema.</p>
        </div>
    </div>
</body>

</html>
