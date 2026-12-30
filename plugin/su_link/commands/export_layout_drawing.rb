require 'securerandom'
require 'tmpdir'
require_relative 'base'
require_relative '../layout_exporter'

module SketchupLink
  module Commands
    # Generates a native SketchUp LayOut (.layout) drawing document from a deduplicated
    # project drawing specification and saves it to a temporary path for the C# server
    # to persist in PostgreSQL.
    class ExportLayoutDrawing < Base
      def execute(request)
        require_keys_with_optional(request, %w[command spec session_token], %w[output_path])
        authenticate(request)

        spec = request['spec']
        raise ArgumentError, 'spec must be a JSON object.' unless spec.is_a?(Hash)

        panels = spec['unique_panels']
        raise ArgumentError, 'spec.unique_panels must be a non-empty JSON array.' unless panels.is_a?(Array) && !panels.empty?

        output_path = request['output_path']
        if output_path.nil? || output_path.to_s.strip.empty?
          output_path = File.join(Dir.tmpdir, 'SketchupLink', "drawing_#{SecureRandom.hex(8)}.layout")
        end

        result = LayoutExporter.new(spec, model: Sketchup.active_model).export(output_path)
        response('export_layout_drawing', result)
      end
    end
  end
end
