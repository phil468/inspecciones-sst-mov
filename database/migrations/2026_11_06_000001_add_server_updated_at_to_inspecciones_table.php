<?php

use Illuminate\Database\Migrations\Migration;
use Illuminate\Database\Schema\Blueprint;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Schema;

return new class extends Migration
{
    /**
     * updated_at no cambia con los resultados ni con las relaciones. Esta columna
     * registra cualquier cambio de la inspección y permite la descarga incremental.
     */
    public function up(): void
    {
        Schema::table('inspecciones', function (Blueprint $table) {
            $table->timestamp('server_updated_at')->nullable()->index();
        });

        DB::table('inspecciones')->update(['server_updated_at' => DB::raw('updated_at')]);
    }

    public function down(): void
    {
        Schema::table('inspecciones', function (Blueprint $table) {
            $table->dropColumn('server_updated_at');
        });
    }
};
